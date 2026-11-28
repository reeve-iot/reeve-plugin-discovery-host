using Reeve.Discovery.Contracts;

namespace Reeve.Discovery.Host;

public interface IDiscoveryReporter
{
    Task PublishAsync(DiscoveryCandidateEnvelope envelope, CancellationToken ct);

    Task PublishInventoryAsync(HardwareInventoryEnvelope inventory, CancellationToken ct);

    Task EnsureStartedAsync(CancellationToken ct);
}
