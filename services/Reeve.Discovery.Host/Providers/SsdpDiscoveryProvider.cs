using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Reeve.Discovery.Contracts;

namespace Reeve.Discovery.Host.Providers;

public partial class SsdpDiscoveryProvider
{
    private static readonly IPAddress MulticastGroup = IPAddress.Parse("239.255.255.250");
    private const int SsdpPort = 1900;

    // Any host on the LAN can answer an M-SEARCH, so everything below bounds what one answer, or a flood of them,
    // can cost the scanner and the backend it reports to.
    internal const int MaxDatagramBytes = 8 * 1024;
    internal const int MaxHeaderValueLength = 512;
    internal const int MaxCandidatesPerScan = 256;
    internal const int MaxCandidatesPerAddress = 64;

    private readonly SsdpOptions _options;
    private readonly IDiscoveryReporter _reporter;
    private readonly ILogger<SsdpDiscoveryProvider> _logger;
    private readonly IPEndPoint _searchEndpoint;

    public SsdpDiscoveryProvider(
        IOptions<DiscoveryHostOptions> options,
        IDiscoveryReporter reporter,
        ILogger<SsdpDiscoveryProvider> logger)
        : this(options, reporter, logger, new IPEndPoint(MulticastGroup, SsdpPort))
    {
    }

    private SsdpDiscoveryProvider(
        IOptions<DiscoveryHostOptions> options,
        IDiscoveryReporter reporter,
        ILogger<SsdpDiscoveryProvider> logger,
        IPEndPoint searchEndpoint)
    {
        _options = options.Value.Ssdp;
        _reporter = reporter;
        _logger = logger;
        _searchEndpoint = searchEndpoint;
    }

    public static SsdpDiscoveryProvider CreateForTests(
        IOptions<DiscoveryHostOptions> options,
        IDiscoveryReporter reporter,
        ILogger<SsdpDiscoveryProvider> logger,
        IPEndPoint searchEndpoint)
        => new(options, reporter, logger, searchEndpoint);

    public virtual async Task RunAsync(CancellationToken ct)
    {
        var rounds = Math.Max(1, _options.Rounds);
        var targets = string.Join(",", _options.ServiceTargets);
        LogScanStarting(rounds, targets);

        var collector = new SsdpCandidateCollector(MaxCandidatesPerScan, MaxCandidatesPerAddress);

        try
        {
            for (var round = 0; round < rounds && !ct.IsCancellationRequested; round++)
            {
                await ScanAsync(collector, ct);
            }
        }
        finally
        {
            if (collector.Rejected > 0)
            {
                _logger.LogWarning(
                    "discovery.ssdp.limit: ignored {Rejected} SSDP answer(s) over the limit of {Total} candidates per scan or {PerAddress} per responding address",
                    collector.Rejected, MaxCandidatesPerScan, MaxCandidatesPerAddress);
            }
        }
    }

    // Each round reports every candidate the scan holds so far, so a report the backend missed in one round is sent
    // again in the next.
    private async Task ScanAsync(SsdpCandidateCollector collector, CancellationToken ct)
    {
        foreach (var target in _options.ServiceTargets)
        {
            if (ct.IsCancellationRequested) break;

            try
            {
                await SendMSearchAsync(target, collector, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "SSDP scan failed for target {Target}", target);
            }
        }

        foreach (var envelope in collector.Candidates)
        {
            await _reporter.PublishAsync(envelope, ct);
        }

        if (collector.Count > 0)
        {
            LogRoundComplete(collector.Count);
        }
    }

    private async Task SendMSearchAsync(
        string searchTarget, SsdpCandidateCollector collector, CancellationToken ct)
    {
        using var udp = new UdpClient();
        udp.EnableBroadcast = true;
        udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
        udp.JoinMulticastGroup(MulticastGroup);

        var msearch =
            $"M-SEARCH * HTTP/1.1\r\n" +
            $"HOST: 239.255.255.250:1900\r\n" +
            $"MAN: \"ssdp:discover\"\r\n" +
            $"MX: 3\r\n" +
            $"ST: {searchTarget}\r\n" +
            $"\r\n";

        var packet = Encoding.UTF8.GetBytes(msearch);
        await udp.SendAsync(packet, packet.Length, _searchEndpoint);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(_options.ResponseTimeoutMs);

        while (true)
        {
            try
            {
                var result = await udp.ReceiveAsync(timeoutCts.Token);
                var envelope = ParseSsdpResponse(result.Buffer, result.RemoteEndPoint);
                if (envelope is not null && collector.TryAdd(envelope, result.RemoteEndPoint.Address))
                {
                    LogResponse(envelope.Identifier, result.RemoteEndPoint.Address);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    internal static DiscoveryCandidateEnvelope? ParseSsdpResponse(byte[] datagram, IPEndPoint remoteEndpoint)
    {
        if (datagram.Length > MaxDatagramBytes)
        {
            return null;
        }

        var responseText = Encoding.UTF8.GetString(datagram);

        if (!responseText.StartsWith("HTTP/1.1 200", StringComparison.OrdinalIgnoreCase) &&
            !responseText.StartsWith("NOTIFY", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var headers = ParseHeaders(responseText);

        if (!headers.TryGetValue("usn", out var usn) || string.IsNullOrEmpty(usn))
        {
            return null;
        }

        headers.TryGetValue("st", out var st);
        headers.TryGetValue("server", out var server);
        headers.TryGetValue("location", out var location);
        headers.TryGetValue("nt", out var nt);

        var serviceType = st ?? nt;

        var metadata = new Dictionary<string, object?>
        {
            [EnvelopeMetadataKeys.SsdpAddress] = remoteEndpoint.Address.ToString(),
            [EnvelopeMetadataKeys.SsdpPort] = (object?)remoteEndpoint.Port
        };

        if (!string.IsNullOrEmpty(serviceType))
        {
            metadata[EnvelopeMetadataKeys.SsdpSt] = serviceType;
        }

        var validLocation = ValidateLocation(location, remoteEndpoint.Address);
        if (validLocation is not null)
        {
            metadata[EnvelopeMetadataKeys.SsdpLocation] = validLocation;
        }

        if (!string.IsNullOrEmpty(server))
        {
            metadata[EnvelopeMetadataKeys.SsdpServer] = server;
        }

        return new DiscoveryCandidateEnvelope(
            Type: "ssdp",
            Identifier: usn,
            Metadata: metadata,
            ObservedAtUtc: DateTimeOffset.UtcNow);
    }

    // LOCATION is the URL of the device description, which a consumer of the candidate may fetch. Keep it only when
    // it is a plain http(s) URL on the address that sent the response, and never one on a loopback, unspecified,
    // multicast, broadcast or cloud metadata address. This narrows where a host on the LAN can point that fetch; it
    // is not a substitute for an egress policy on whatever does the fetching, since UDP source addresses can be
    // forged. The URL is passed on in its canonical form, so a consumer cannot read an unusual host spelling such as
    // http://0xC0A80114/ as a different host.
    internal static string? ValidateLocation(string? location, IPAddress responder)
    {
        if (string.IsNullOrEmpty(location) ||
            !Uri.TryCreate(location, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            (uri.HostNameType != UriHostNameType.IPv4 && uri.HostNameType != UriHostNameType.IPv6) ||
            !IPAddress.TryParse(uri.DnsSafeHost, out var parsed))
        {
            return null;
        }

        var host = Normalize(parsed);
        if (!host.Equals(Normalize(responder)) || IsForbiddenTarget(host))
        {
            return null;
        }

        // Canonical form percent-encodes, so it can be longer than the header it came from.
        var canonical = uri.AbsoluteUri;
        return canonical.Length <= MaxHeaderValueLength ? canonical : null;

        static IPAddress Normalize(IPAddress address) =>
            address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
    }

    private static readonly IPAddress[] MetadataAddresses =
    [
        IPAddress.Parse("169.254.169.254"),
        IPAddress.Parse("168.63.129.16"),
        IPAddress.Parse("100.100.100.200"),
        IPAddress.Parse("fd00:ec2::254"),
    ];

    private static bool IsForbiddenTarget(IPAddress address)
    {
        if (IPAddress.IsLoopback(address) || address.IsIPv6Multicast || MetadataAddresses.Contains(address))
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();

            // 0/8, multicast and reserved (224/4, 240/4, which includes 255.255.255.255), and the link-local ranges
            // that hold cloud metadata and credential endpoints (169.254.169.0/24, 169.254.170.0/24, e.g. the ECS
            // and EKS Pod Identity credential agents). The rest of 169.254/16 stays open for UPnP AutoIP devices.
            return b[0] == 0 || b[0] >= 224 || (b[0] == 169 && b[1] == 254 && b[2] is 169 or 170);
        }

        return address.Equals(IPAddress.IPv6Any);
    }

    private static Dictionary<string, string> ParseHeaders(string responseText)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var lines = responseText.Split('\n');

        foreach (var line in lines.Skip(1))
        {
            if (string.IsNullOrWhiteSpace(line)) break;

            var colonIdx = line.IndexOf(':', StringComparison.Ordinal);
            if (colonIdx <= 0) continue;

            var key = line[..colonIdx].Trim();
            var value = line[(colonIdx + 1)..].Trim();

            // A value with control or invisible formatting characters (a stray CR, ESC, NUL, a bidi override) or of
            // unreasonable length is dropped rather than passed on to the logs and the backend.
            if (!DeviceText.IsSafe(value, MaxHeaderValueLength)) continue;

            headers.TryAdd(key, value);
        }

        return headers;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "SSDP scan starting. Rounds={Rounds} Targets={Targets}")]
    private partial void LogScanStarting(int rounds, string targets);

    [LoggerMessage(Level = LogLevel.Debug, Message = "SSDP round complete. {Count} unique candidates so far.")]
    private partial void LogRoundComplete(int count);

    [LoggerMessage(Level = LogLevel.Debug, Message = "SSDP response: usn={Usn} address={Address}")]
    private partial void LogResponse(string usn, IPAddress address);
}
