using Reeve.PluginAbstractions;

namespace Reeve.Plugins.DiscoveryHost;

public sealed class DiscoveryHostPluginRegistration : IPluginRegistration
{
    public IReadOnlyCollection<IPluginFactory> GetPluginFactories() => [new DiscoveryHostPluginFactory()];
}
