using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Reeve.Discovery.Contracts;

namespace Reeve.Discovery.Host.Providers;

public class SsdpDiscoveryProvider
{
    private static readonly IPAddress MulticastGroup = IPAddress.Parse("239.255.255.250");
    private const int SsdpPort = 1900;

    // Any host on the LAN can answer an M-SEARCH, so everything below bounds what one answer, or a flood of them,
    // can cost the scanner and the backend it reports to.
    internal const int MaxDatagramBytes = 8 * 1024;
    internal const int MaxHeaderValueLength = 512;
    internal const int MaxCandidatesPerScan = 256;

    private readonly SsdpOptions _options;
    private readonly IDiscoveryReporter _reporter;
    private readonly ILogger<SsdpDiscoveryProvider> _logger;

    public SsdpDiscoveryProvider(
        IOptions<DiscoveryHostOptions> options,
        IDiscoveryReporter reporter,
        ILogger<SsdpDiscoveryProvider> logger)
    {
        _options = options.Value.Ssdp;
        _reporter = reporter;
        _logger = logger;
    }

    public virtual async Task RunAsync(CancellationToken ct)
    {
        var rounds = Math.Max(1, _options.Rounds);
        _logger.LogInformation("SSDP scan starting. Rounds={Rounds} Targets={Targets}",
            rounds, string.Join(",", _options.ServiceTargets));

        for (var round = 0; round < rounds && !ct.IsCancellationRequested; round++)
        {
            await ScanAsync(ct);
        }
    }

    private async Task ScanAsync(CancellationToken ct)
    {
        var discovered = new Dictionary<string, DiscoveryCandidateEnvelope>(StringComparer.OrdinalIgnoreCase);

        foreach (var target in _options.ServiceTargets)
        {
            if (ct.IsCancellationRequested) break;

            if (discovered.Count >= MaxCandidatesPerScan) break;

            try
            {
                var responses = await SendMSearchAsync(target, MaxCandidatesPerScan - discovered.Count, ct);
                foreach (var (usn, envelope) in responses)
                {
                    discovered.TryAdd(usn, envelope);
                }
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

        foreach (var envelope in discovered.Values)
        {
            await _reporter.PublishAsync(envelope, ct);
        }

        if (discovered.Count > 0)
        {
            _logger.LogDebug("SSDP scan complete. Found {Count} unique candidates.", discovered.Count);
        }
    }

    private async Task<Dictionary<string, DiscoveryCandidateEnvelope>> SendMSearchAsync(
        string searchTarget, int capacity, CancellationToken ct)
    {
        var results = new Dictionary<string, DiscoveryCandidateEnvelope>(StringComparer.OrdinalIgnoreCase);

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
        var endpoint = new IPEndPoint(MulticastGroup, SsdpPort);
        await udp.SendAsync(packet, packet.Length, endpoint);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(_options.ResponseTimeoutMs);

        while (true)
        {
            try
            {
                var result = await udp.ReceiveAsync(timeoutCts.Token);
                var envelope = ParseSsdpResponse(result.Buffer, result.RemoteEndPoint);
                if (envelope is null)
                {
                    continue;
                }

                if (!TryCollect(results, envelope, capacity))
                {
                    _logger.LogWarning(
                        "SSDP scan for {Target} stopped listening after {Count} candidates; further responses are ignored.",
                        searchTarget, results.Count);
                    break;
                }

                _logger.LogDebug("SSDP response: usn={Usn} address={Address}", envelope.Identifier, result.RemoteEndPoint.Address);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        return results;
    }

    // Adds a candidate unless it is already known. Returns false, adding nothing, once the results hold capacity
    // candidates and this one is new.
    internal static bool TryCollect(
        Dictionary<string, DiscoveryCandidateEnvelope> results, DiscoveryCandidateEnvelope envelope, int capacity)
    {
        if (results.ContainsKey(envelope.Identifier))
        {
            return true;
        }

        if (results.Count >= capacity)
        {
            return false;
        }

        results.Add(envelope.Identifier, envelope);
        return true;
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
    // it is a plain http(s) URL on the address that sent the response, so a host on the LAN cannot point that fetch
    // at another host, such as a cloud metadata endpoint or a service on the node.
    internal static string? ValidateLocation(string? location, IPAddress responder)
    {
        if (string.IsNullOrEmpty(location) ||
            !Uri.TryCreate(location, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            (uri.HostNameType != UriHostNameType.IPv4 && uri.HostNameType != UriHostNameType.IPv6) ||
            !IPAddress.TryParse(uri.DnsSafeHost, out var host))
        {
            return null;
        }

        return Normalize(host).Equals(Normalize(responder)) ? location : null;

        static IPAddress Normalize(IPAddress address) =>
            address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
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

            // A value with control characters (a stray CR, ESC, NUL) or of unreasonable length is dropped rather
            // than passed on to the logs and the backend.
            if (value.Length > MaxHeaderValueLength || value.Any(char.IsControl)) continue;

            headers.TryAdd(key, value);
        }

        return headers;
    }
}
