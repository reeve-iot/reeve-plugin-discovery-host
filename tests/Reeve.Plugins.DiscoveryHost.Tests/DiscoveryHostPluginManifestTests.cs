using System.Text.Json;
using AwesomeAssertions;
using Reeve.PluginAbstractions;
using Reeve.Plugins.DiscoveryHost;

namespace Reeve.Plugins.DiscoveryHost.Tests;

public sealed class DiscoveryHostPluginManifestTests
{
    private static readonly IPluginFactory Factory = new DiscoveryHostPluginFactory();

    private static JsonDocument RootManifest()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "reeve-plugin.json")))
            dir = dir.Parent;
        dir.Should().NotBeNull("reeve-plugin.json must be locatable from the test output dir");
        return JsonDocument.Parse(File.ReadAllText(Path.Combine(dir!.FullName, "reeve-plugin.json")));
    }

    private static JsonElement Workload(JsonDocument manifest)
    {
        var workloads = manifest.RootElement.GetProperty("deployment").GetProperty("workloads");
        workloads.GetArrayLength().Should().Be(1);
        return workloads[0];
    }

    [Fact]
    public void Factory_declares_discovery_host_identity_and_is_not_a_system_plugin()
    {
        Factory.PluginTypeId.Should().Be("discovery-host");
        Factory.DisplayName.Should().Be("Discovery Host");
        Factory.Category.Should().Be(PluginCategory.Input);
        Factory.IsSystem.Should().BeFalse("the operator installs the plugin from the marketplace");
        Factory.ConfigurationSchema.Should().BeEmpty("the scan workload is configured through deployment parameters");
    }

    [Fact]
    public void Registration_exports_exactly_the_discovery_host_factory()
    {
        var exported = new DiscoveryHostPluginRegistration().GetPluginFactories();
        exported.Should().ContainSingle().Which.PluginTypeId.Should().Be("discovery-host");
    }

    [Fact]
    public void Create_returns_a_plugin_that_reports_healthy()
    {
        var plugin = Factory.Create(Guid.NewGuid(), new Dictionary<string, string>(), host: null!);

        plugin.Should().NotBeNull();
        plugin.GetHealth().Status.Should().Be(PluginHealthStatus.Healthy);
    }

    [Fact]
    public void Manifest_permissions_match_the_factory_requested_permissions()
    {
        using var doc = RootManifest();

        var manifestCodes = doc.RootElement.GetProperty("permissions").EnumerateArray()
            .Select(p => p.GetProperty("code").GetString()!)
            .ToArray();

        manifestCodes.Should().BeEquivalentTo(Factory.RequestedPermissions);
    }

    [Fact]
    public void Manifest_plugin_type_id_matches_the_factory()
    {
        using var doc = RootManifest();

        doc.RootElement.GetProperty("pluginTypeId").GetString().Should().Be(Factory.PluginTypeId);
    }

    [Fact]
    public void Manifest_dll_asset_name_is_the_plugin_assembly_file_name()
    {
        using var doc = RootManifest();

        var assemblyFile = Path.GetFileName(typeof(DiscoveryHostPluginFactory).Assembly.Location);

        doc.RootElement.GetProperty("dllAssetName").GetString().Should().Be(assemblyFile);
    }

    [Fact]
    public void Every_parameter_env_reference_and_hostpath_names_a_declared_parameter()
    {
        using var doc = RootManifest();
        var workload = Workload(doc);
        var declared = workload.GetProperty("parameters").EnumerateArray()
            .ToDictionary(p => p.GetProperty("name").GetString()!, p => p);

        foreach (var mount in workload.GetProperty("privileges").GetProperty("hostPaths").EnumerateArray())
        {
            var name = mount.GetProperty("parameter").GetString()!;
            declared.Should().ContainKey(name, "a hostPath mount needs a parameter to bind");
            declared[name].GetProperty("type").GetString().Should().Be("hostPath");
        }

        foreach (var entry in workload.GetProperty("env").EnumerateArray())
        {
            var from = entry.GetProperty("from").GetString()!;
            if (!from.StartsWith("parameter:", StringComparison.Ordinal))
                continue;
            declared.Should().ContainKey(from["parameter:".Length..], "an env entry needs a declared parameter to read");
        }
    }
}
