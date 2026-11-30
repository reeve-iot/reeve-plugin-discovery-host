using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.Configuration;

namespace Reeve.Discovery.Host.Tests;

public sealed class ManifestAgreementTests
{
    private static JsonElement Workload(JsonDocument manifest)
    {
        var workloads = manifest.RootElement.GetProperty("deployment").GetProperty("workloads");
        workloads.GetArrayLength().Should().Be(1);
        return workloads[0];
    }

    private static Dictionary<string, string> EnvSources(JsonElement workload) =>
        workload.GetProperty("env").EnumerateArray()
            .ToDictionary(e => e.GetProperty("name").GetString()!, e => e.GetProperty("from").GetString()!);

    [Fact]
    public void The_workload_hands_the_scanner_the_backend_url_and_workload_token_it_reads()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(TestSupport.RepositoryFile("reeve-plugin.json")));

        var env = EnvSources(Workload(manifest));

        env[BackendDiscoveryReporter.BackendUrlEnvVar].Should().Be("bootstrap:backendBaseUrl");
        env[BackendDiscoveryReporter.WorkloadTokenEnvVar].Should().Be("bootstrap:workloadToken");
    }

    [Fact]
    public void Every_discovery_host_env_name_in_the_manifest_changes_an_option_of_the_scanner()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(TestSupport.RepositoryFile("reeve-plugin.json")));
        var names = EnvSources(Workload(manifest)).Keys
            .Where(n => n.StartsWith("Discovery__Host__", StringComparison.Ordinal))
            .ToList();
        foreach (var provider in new[] { "Ssdp", "Usb", "Gpu" })
        {
            names.Count(n => n == $"Discovery__Host__{provider}__Enabled").Should().Be(1, $"the manifest must expose the {provider} toggle once");
        }

        var parameterSourced = EnvSources(Workload(manifest))
            .Where(e => e.Key.EndsWith("__Enabled", StringComparison.Ordinal) && e.Key.StartsWith("Discovery__Host__", StringComparison.Ordinal))
            .Select(e => e.Value);
        parameterSourced.Should().NotBeEmpty().And.OnlyContain(v => v.StartsWith("parameter:", StringComparison.Ordinal));

        foreach (var name in names)
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [name.Replace("__", ":")] = "false" })
                .Build();

            var options = configuration.GetSection("Discovery:Host").Get<DiscoveryHostOptions>();

            var enabled = new[] { options?.Ssdp.Enabled, options?.Usb.Enabled, options?.Gpu.Enabled };
            enabled.Count(e => e == false).Should().Be(1, $"{name} must switch off exactly one provider");
        }
    }

    [Fact]
    public void The_workload_declares_the_backend_rest_privilege_the_scanner_posts_with()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(TestSupport.RepositoryFile("reeve-plugin.json")));

        Workload(manifest).GetProperty("privileges").GetProperty("callsBackendRest").GetBoolean().Should().BeTrue();
    }
}
