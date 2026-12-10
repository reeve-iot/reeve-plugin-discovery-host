using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Reeve.Discovery.Contracts;
using Reeve.Discovery.Host.Providers;

namespace Reeve.Discovery.Host.Tests;

public sealed class GpuDiscoveryProviderTests
{
    private static GpuDiscoveryProvider Build(
        IDiscoveryReporter reporter,
        string driPath,
        string? nodeName = "worker-node-7",
        RenderNodeStatReader? statReader = null,
        RenderNodeIdentityReader? identityReader = null)
        => GpuDiscoveryProvider.CreateForTests(
            Options.Create(new DiscoveryHostOptions { Gpu = new GpuOptions { Enabled = true }, NodeName = nodeName }),
            reporter,
            NullLogger<GpuDiscoveryProvider>.Instance,
            driPath,
            statReader ?? (_ => new RenderNodeStat(993, "660")),
            identityReader ?? (_ => null));

    [Fact]
    public async Task Publishes_one_inventory_envelope_per_render_node()
    {
        using var dri = new FakeDri("renderD128", "renderD129");
        var reporter = Substitute.For<IDiscoveryReporter>();

        await Build(reporter, dri.Path).RunAsync(CancellationToken.None);

        await reporter.Received(2).PublishInventoryAsync(Arg.Any<HardwareInventoryEnvelope>(), Arg.Any<CancellationToken>());
        await reporter.Received(1).PublishInventoryAsync(
            Arg.Is<HardwareInventoryEnvelope>(e =>
                e.NodeName == "worker-node-7"
                && e.DeviceKind == "gpu-render"
                && e.DevicePath == Path.Combine(dri.Path, "renderD128")
                && e.Label == "renderD128"
                && (int)e.Attributes["gid"]! == 993),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Never_publishes_an_adoption_candidate()
    {
        using var dri = new FakeDri("renderD128");
        var reporter = Substitute.For<IDiscoveryReporter>();

        await Build(reporter, dri.Path).RunAsync(CancellationToken.None);

        await reporter.DidNotReceive().PublishAsync(Arg.Any<DiscoveryCandidateEnvelope>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Reports_only_render_nodes_never_the_privileged_card_node_or_by_path_directory()
    {
        using var dri = new FakeDri("renderD128", "card0", "card1");
        dri.AddSubdirectory("by-path");
        var reporter = Substitute.For<IDiscoveryReporter>();
        var published = new List<HardwareInventoryEnvelope>();
        _ = reporter.PublishInventoryAsync(Arg.Do<HardwareInventoryEnvelope>(published.Add), Arg.Any<CancellationToken>());

        await Build(reporter, dri.Path).RunAsync(CancellationToken.None);

        published.Select(e => e.Label).Should().BeEquivalentTo(["renderD128"]);
    }

    [Fact]
    public async Task An_absent_dri_directory_reports_nothing_and_does_not_throw()
    {
        var reporter = Substitute.For<IDiscoveryReporter>();
        var missing = Path.Combine(Path.GetTempPath(), "gpu-absent-" + Guid.NewGuid().ToString("N"));

        var run = async () => await Build(reporter, missing).RunAsync(CancellationToken.None);

        await run.Should().NotThrowAsync();
        await reporter.DidNotReceive().PublishInventoryAsync(Arg.Any<HardwareInventoryEnvelope>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_blank_node_name_publishes_nothing(string? nodeName)
    {
        using var dri = new FakeDri("renderD128");
        var reporter = Substitute.For<IDiscoveryReporter>();

        await Build(reporter, dri.Path, nodeName).RunAsync(CancellationToken.None);

        await reporter.DidNotReceive().PublishInventoryAsync(Arg.Any<HardwareInventoryEnvelope>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_failed_stat_still_reports_the_device_but_without_a_group_attribute()
    {
        using var dri = new FakeDri("renderD128");
        var reporter = Substitute.For<IDiscoveryReporter>();
        var published = new List<HardwareInventoryEnvelope>();
        _ = reporter.PublishInventoryAsync(Arg.Do<HardwareInventoryEnvelope>(published.Add), Arg.Any<CancellationToken>());

        await Build(reporter, dri.Path, statReader: _ => null).RunAsync(CancellationToken.None);

        published.Should().ContainSingle();
        published[0].DevicePath.Should().Be(Path.Combine(dri.Path, "renderD128"));
        published[0].Attributes.Should().NotContainKey("gid");
    }

    [Fact]
    public async Task Labels_each_render_node_from_the_identity_the_reader_returns()
    {
        using var dri = new FakeDri("renderD128", "renderD129");
        var reporter = Substitute.For<IDiscoveryReporter>();
        var published = new List<HardwareInventoryEnvelope>();
        _ = reporter.PublishInventoryAsync(Arg.Do<HardwareInventoryEnvelope>(published.Add), Arg.Any<CancellationToken>());
        RenderNodeIdentityReader identities = p => p.EndsWith("renderD128", StringComparison.Ordinal)
            ? new RenderNodeIdentity("i915", "8086", "46A6", "0000:00:02.0", "Onboard - Video")
            : new RenderNodeIdentity("i915", "8086", "56A6", "0000:03:00.0", null);

        await Build(reporter, dri.Path, identityReader: identities).RunAsync(CancellationToken.None);

        published.Select(e => e.Label).Should()
            .BeEquivalentTo(["Intel i915 8086:46A6 — Onboard - Video", "Intel i915 8086:56A6 @ 0000:03:00.0"]);
        published.Should().NotBeEmpty().And.AllSatisfy(e => e.Attributes.Should().ContainKey("driver").WhoseValue.Should().Be("i915"));
    }

    [Fact]
    public async Task A_failed_identity_read_still_reports_the_device_with_its_group_and_basename_label()
    {
        using var dri = new FakeDri("renderD128");
        var reporter = Substitute.For<IDiscoveryReporter>();
        var published = new List<HardwareInventoryEnvelope>();
        _ = reporter.PublishInventoryAsync(Arg.Do<HardwareInventoryEnvelope>(published.Add), Arg.Any<CancellationToken>());

        await Build(reporter, dri.Path, identityReader: _ => null).RunAsync(CancellationToken.None);

        published.Should().ContainSingle();
        published[0].Label.Should().Be("renderD128");
        published[0].Attributes.Should().ContainKey("gid").WhoseValue.Should().Be(993);
        published[0].Attributes.Should().NotContainKeys("driver", "vendorId", "deviceId", "pciSlot");
    }

    [Fact]
    public async Task A_throwing_stat_does_not_take_the_scan_down()
    {
        using var dri = new FakeDri("renderD128", "renderD129");
        var reporter = Substitute.For<IDiscoveryReporter>();
        var published = new List<HardwareInventoryEnvelope>();
        _ = reporter.PublishInventoryAsync(Arg.Do<HardwareInventoryEnvelope>(published.Add), Arg.Any<CancellationToken>());
        RenderNodeStatReader boom = p =>
            p.EndsWith("renderD128", StringComparison.Ordinal) ? throw new IOException("stat blew up") : new RenderNodeStat(993, "660");

        var run = async () => await Build(reporter, dri.Path, statReader: boom).RunAsync(CancellationToken.None);

        await run.Should().NotThrowAsync();
        published.Select(e => e.Label).Should().BeEquivalentTo(["renderD129"]);
    }

    [Fact]
    public async Task An_already_cancelled_token_publishes_nothing()
    {
        using var dri = new FakeDri("renderD128");
        var reporter = Substitute.For<IDiscoveryReporter>();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Build(reporter, dri.Path).RunAsync(cts.Token);

        await reporter.DidNotReceive().PublishInventoryAsync(Arg.Any<HardwareInventoryEnvelope>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_unreadable_dri_directory_reports_nothing_and_does_not_throw()
    {
        if (!OperatingSystem.IsLinux() || Environment.IsPrivilegedProcess)
        {
            return;
        }

        using var dri = new FakeDri("renderD128");
        File.SetUnixFileMode(dri.Path, UnixFileMode.None);
        try
        {
            var reporter = Substitute.For<IDiscoveryReporter>();

            var run = async () => await Build(reporter, dri.Path).RunAsync(CancellationToken.None);

            await run.Should().NotThrowAsync();
            await reporter.DidNotReceive().PublishInventoryAsync(Arg.Any<HardwareInventoryEnvelope>(), Arg.Any<CancellationToken>());
        }
        finally
        {
            File.SetUnixFileMode(dri.Path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public async Task RunAsync_returns_after_one_pass()
    {
        using var dri = new FakeDri("renderD128");
        var reporter = Substitute.For<IDiscoveryReporter>();

        var run = Build(reporter, dri.Path).RunAsync(CancellationToken.None);

        (await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(15))))
            .Should().Be(run, "the GPU scan must return after one /dev/dri pass");
        await run;
    }

    private sealed class FakeDri : IDisposable
    {
        public string Path { get; }

        public FakeDri(params string[] entryNames)
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gpu-dri-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
            foreach (var name in entryNames)
            {
                File.WriteAllText(System.IO.Path.Combine(Path, name), string.Empty);
            }
        }

        public void AddSubdirectory(string name) => Directory.CreateDirectory(System.IO.Path.Combine(Path, name));

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); } catch { }
        }
    }
}
