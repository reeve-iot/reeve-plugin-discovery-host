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

            try
            {
                var responses = await SendMSearchAsync(target, ct);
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
        string searchTarget, CancellationToken ct)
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
                var responseText = Encoding.UTF8.GetString(result.Buffer);
                var envelope = ParseSsdpResponse(responseText, result.RemoteEndPoint);
                if (envelope != null && !string.IsNullOrEmpty(envelope.Identifier))
                {
                    results.TryAdd(envelope.Identifier, envelope);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        return results;
    }

    private DiscoveryCandidateEnvelope? ParseSsdpResponse(string responseText, IPEndPoint remoteEndpoint)
    {
        if (!responseText.StartsWith("HTTP/1.1 200", StringComparison.OrdinalIgnoreCase) &&
            !responseText.StartsWith("NOTIFY", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var headers = ParseHeaders(responseText);

        if (!headers.TryGetValue("usn", out var usn) || string.IsNullOrWhiteSpace(usn))
        {
            return null;
        }

        headers.TryGetValue("st", out var st);
        headers.TryGetValue("server", out var server);
        headers.TryGetValue("location", out var location);
        headers.TryGetValue("nt", out var nt);

        var serviceType = st ?? nt ?? string.Empty;

        var metadata = new Dictionary<string, object?>
        {
            [EnvelopeMetadataKeys.SsdpAddress] = remoteEndpoint.Address.ToString(),
            [EnvelopeMetadataKeys.SsdpPort] = (object?)remoteEndpoint.Port
        };

        if (!string.IsNullOrEmpty(serviceType))
        {
            metadata[EnvelopeMetadataKeys.SsdpSt] = serviceType;
        }

        if (!string.IsNullOrEmpty(location))
        {
            metadata[EnvelopeMetadataKeys.SsdpLocation] = location;
        }

        if (!string.IsNullOrEmpty(server))
        {
            metadata[EnvelopeMetadataKeys.SsdpServer] = server;
        }

        _logger.LogDebug("SSDP response: usn={Usn} st={St} address={Address}", usn, serviceType, remoteEndpoint.Address);

        return new DiscoveryCandidateEnvelope(
            Type: "ssdp",
            Identifier: usn,
            Metadata: metadata,
            ObservedAtUtc: DateTimeOffset.UtcNow);
    }

    private static Dictionary<string, string> ParseHeaders(string responseText)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var lines = responseText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        foreach (var line in lines.Skip(1))
        {
            var colonIdx = line.IndexOf(':', StringComparison.Ordinal);
            if (colonIdx <= 0) continue;

            var key = line[..colonIdx].Trim();
            var value = line[(colonIdx + 1)..].Trim();
            headers.TryAdd(key, value);
        }

        return headers;
    }
}
