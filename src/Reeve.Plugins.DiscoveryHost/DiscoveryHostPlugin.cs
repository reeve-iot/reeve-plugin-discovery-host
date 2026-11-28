using Reeve.PluginAbstractions;

namespace Reeve.Plugins.DiscoveryHost;

public sealed class DiscoveryHostPlugin : IReevePlugin
{
    public DiscoveryHostPlugin(Guid instanceId, IReadOnlyDictionary<string, string> config, IPluginHostServices host)
    {
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public PluginHealthReport GetHealth() => new(
        PluginHealthStatus.Healthy,
        "The plugin runs nothing itself. Start a scan from the workload's Deployment page.",
        DateTimeOffset.UtcNow);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
