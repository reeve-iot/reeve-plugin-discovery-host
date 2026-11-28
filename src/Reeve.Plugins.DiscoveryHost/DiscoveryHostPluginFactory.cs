using Reeve.PluginAbstractions;

namespace Reeve.Plugins.DiscoveryHost;

public sealed class DiscoveryHostPluginFactory : IPluginFactory
{
    public string PluginTypeId => "discovery-host";
    public string DisplayName => "Discovery Host";
    public string Description =>
        "Scans each node for UPnP and USB devices that Reeve can offer for adoption, and lists the node's USB-serial ports and GPU render nodes so other workloads can be given one.";
    public PluginCategory Category => PluginCategory.Input;

    public IReadOnlyList<string> RequestedPermissions =>
        new[] { PluginPermissions.WorkloadsDeploy };

    public IReadOnlyCollection<PluginConfigField> ConfigurationSchema => [];

    public IReevePlugin Create(Guid instanceId, IReadOnlyDictionary<string, string> config, IPluginHostServices host) =>
        new DiscoveryHostPlugin(instanceId, config, host);
}
