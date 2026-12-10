using System.Net.Http.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;
using Reeve.Discovery.Contracts;

namespace Reeve.Discovery.Host;

public sealed partial class BackendDiscoveryReporter : IDiscoveryReporter
{
    internal const string DiscoveryCandidatesPath = "api/workloads/self/discovery-candidates";
    internal const string HardwareInventoryPath = "api/workloads/self/hardware-inventory";

    internal const string BackendUrlEnvVar = "REEVE_BACKEND_URL";
    internal const string WorkloadTokenEnvVar = "REEVE_WORKLOAD_TOKEN";

    private readonly HttpClient _http;
    private readonly ILogger<BackendDiscoveryReporter> _logger;

    public BackendDiscoveryReporter(
        HttpClient http,
        ILogger<BackendDiscoveryReporter> logger)
    {
        _http = http;
        _logger = logger;
    }

    public Task EnsureStartedAsync(CancellationToken ct)
    {
        var backendUrl = Environment.GetEnvironmentVariable(BackendUrlEnvVar);
        if (string.IsNullOrWhiteSpace(backendUrl))
        {
            throw new InvalidOperationException(
                $"{BackendUrlEnvVar} environment variable is required but was not set. " +
                "The scanner cannot report to Reeve without it.");
        }

        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(WorkloadTokenEnvVar)))
        {
            throw new InvalidOperationException(
                $"{WorkloadTokenEnvVar} environment variable is required but was not set. " +
                "The scanner cannot authenticate to Reeve without it.");
        }

        LogReporting(backendUrl);
        return Task.CompletedTask;
    }

    public async Task PublishAsync(DiscoveryCandidateEnvelope envelope, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(envelope.Type))
        {
            _logger.LogWarning("Dropping discovery envelope with missing Type field");
            return;
        }

        await PostBatchAsync(DiscoveryCandidatesPath, new[] { envelope }, DiscoveryHostJson.Default.DiscoveryCandidateEnvelopeArray, provider: envelope.Type, ct);
    }

    public async Task PublishInventoryAsync(HardwareInventoryEnvelope inventory, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(inventory.NodeName) || string.IsNullOrWhiteSpace(inventory.DevicePath))
        {
            _logger.LogWarning("Dropping hardware-inventory envelope with missing NodeName/DevicePath");
            return;
        }

        await PostBatchAsync(HardwareInventoryPath, new[] { inventory }, DiscoveryHostJson.Default.HardwareInventoryEnvelopeArray, provider: "inventory", ct);
    }

    private async Task PostBatchAsync<T>(string path, T[] batch, JsonTypeInfo<T[]> batchTypeInfo, string provider, CancellationToken ct)
    {
        try
        {
            using var response = await _http.PostAsJsonAsync(path, batch, batchTypeInfo, ct);

            if (response.IsSuccessStatusCode)
            {
                LogReported(provider, path, (int)response.StatusCode);
                return;
            }

            _logger.LogWarning("Failed to report {Provider} batch to {Path}: backend returned {Status}",
                provider, path, (int)response.StatusCode);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Failed to report {Provider} batch to {Path}", provider, path);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "discovery.host.backend: reporting to {BackendUrl}")]
    private partial void LogReporting(string backendUrl);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Reported {Provider} batch to {Path}: {Status}")]
    private partial void LogReported(string provider, string path, int status);
}
