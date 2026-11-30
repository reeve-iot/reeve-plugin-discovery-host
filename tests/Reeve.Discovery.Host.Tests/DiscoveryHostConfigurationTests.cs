using AwesomeAssertions;
using Microsoft.Extensions.Configuration;

namespace Reeve.Discovery.Host.Tests;

public sealed class DiscoveryHostConfigurationTests
{
    private static DiscoveryHostOptions Bind(IReadOnlyDictionary<string, string?>? overrides = null)
    {
        var builder = new ConfigurationBuilder()
            .AddJsonFile(TestSupport.RepositoryFile("services/Reeve.Discovery.Host/appsettings.json"), optional: false);
        if (overrides is not null)
        {
            builder.AddInMemoryCollection(overrides);
        }

        return builder.Build().GetSection("Discovery:Host").Get<DiscoveryHostOptions>()!;
    }

    [Fact]
    public void An_environment_style_override_replaces_the_shipped_service_targets()
    {
        var options = Bind(new Dictionary<string, string?> { ["Discovery:Host:Ssdp:ServiceTargets:0"] = "x" });

        options.Ssdp.ServiceTargets.Should().Equal("x");
    }
}
