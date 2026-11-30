using AwesomeAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Reeve.Discovery.Host.Providers;

namespace Reeve.Discovery.Host.Tests;

public sealed class DiscoveryWorkerTests
{
    private static readonly TimeSpan Slack = TimeSpan.FromSeconds(10);

    private sealed class RecordingSsdp : SsdpDiscoveryProvider
    {
        private readonly Func<CancellationToken, Task>? _behavior;
        public int RunCount { get; private set; }

        public RecordingSsdp(DiscoveryHostOptions options, IDiscoveryReporter reporter, Func<CancellationToken, Task>? behavior = null)
            : base(Options.Create(options), reporter, NullLogger<SsdpDiscoveryProvider>.Instance)
            => _behavior = behavior;

        public override async Task RunAsync(CancellationToken ct)
        {
            RunCount++;
            if (_behavior != null) await _behavior(ct);
        }
    }

    private sealed class RecordingUsb : UsbDiscoveryProvider
    {
        private readonly Func<CancellationToken, Task>? _behavior;
        public int RunCount { get; private set; }

        public RecordingUsb(DiscoveryHostOptions options, IDiscoveryReporter reporter, Func<CancellationToken, Task>? behavior = null)
            : base(Options.Create(options), reporter, NullLogger<UsbDiscoveryProvider>.Instance)
            => _behavior = behavior;

        public override async Task RunAsync(CancellationToken ct)
        {
            RunCount++;
            if (_behavior != null) await _behavior(ct);
        }
    }

    private sealed class RecordingGpu : GpuDiscoveryProvider
    {
        private readonly Func<CancellationToken, Task>? _behavior;
        public int RunCount { get; private set; }

        public RecordingGpu(DiscoveryHostOptions options, IDiscoveryReporter reporter, Func<CancellationToken, Task>? behavior = null)
            : base(Options.Create(options), reporter, NullLogger<GpuDiscoveryProvider>.Instance)
            => _behavior = behavior;

        public override async Task RunAsync(CancellationToken ct)
        {
            RunCount++;
            if (_behavior != null) await _behavior(ct);
        }
    }

    private static DiscoveryWorker BuildWorker(
        DiscoveryHostOptions options,
        IDiscoveryReporter reporter,
        FakeHostApplicationLifetime lifetime,
        SsdpDiscoveryProvider ssdp,
        UsbDiscoveryProvider usb,
        GpuDiscoveryProvider gpu,
        ILogger<DiscoveryWorker>? logger = null)
        => new(
            Options.Create(options),
            reporter,
            ssdp,
            usb,
            gpu,
            lifetime,
            logger ?? NullLogger<DiscoveryWorker>.Instance);

    [Fact]
    public async Task Worker_runs_each_enabled_provider_once_then_requests_shutdown()
    {
        var options = new DiscoveryHostOptions
        {
            Ssdp = new SsdpOptions { Enabled = true },
            Usb = new UsbOptions { Enabled = true },
            Gpu = new GpuOptions { Enabled = true },
            GlobalDeadlineSeconds = 30,
        };
        var reporter = Substitute.For<IDiscoveryReporter>();
        var lifetime = new FakeHostApplicationLifetime();
        var ssdp = new RecordingSsdp(options, reporter);
        var usb = new RecordingUsb(options, reporter);
        var gpu = new RecordingGpu(options, reporter);

        var worker = BuildWorker(options, reporter, lifetime, ssdp, usb, gpu);

        await worker.StartAsync(CancellationToken.None);
        (await Task.WhenAny(lifetime.StopRequested, Task.Delay(Slack)))
            .Should().Be(lifetime.StopRequested, "the worker must terminate the process after its run");
        await worker.StopAsync(CancellationToken.None);

        ssdp.RunCount.Should().Be(1);
        usb.RunCount.Should().Be(1);
        gpu.RunCount.Should().Be(1);
        lifetime.StopApplicationCallCount.Should().Be(1);
        await reporter.Received(1).EnsureStartedAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Worker_with_no_providers_enabled_still_requests_shutdown()
    {
        var options = new DiscoveryHostOptions
        {
            Ssdp = new SsdpOptions { Enabled = false },
            Usb = new UsbOptions { Enabled = false },
            Gpu = new GpuOptions { Enabled = false },
            GlobalDeadlineSeconds = 30,
        };
        var reporter = Substitute.For<IDiscoveryReporter>();
        var lifetime = new FakeHostApplicationLifetime();
        var ssdp = new RecordingSsdp(options, reporter);
        var usb = new RecordingUsb(options, reporter);
        var gpu = new RecordingGpu(options, reporter);

        var worker = BuildWorker(options, reporter, lifetime, ssdp, usb, gpu);

        await worker.StartAsync(CancellationToken.None);
        (await Task.WhenAny(lifetime.StopRequested, Task.Delay(Slack)))
            .Should().Be(lifetime.StopRequested);
        await worker.StopAsync(CancellationToken.None);

        ssdp.RunCount.Should().Be(0);
        usb.RunCount.Should().Be(0);
        gpu.RunCount.Should().Be(0);
        lifetime.StopApplicationCallCount.Should().Be(1);
    }

    [Fact]
    public async Task Worker_deadline_cuts_off_a_hanging_provider_and_still_terminates()
    {
        var options = new DiscoveryHostOptions
        {
            Ssdp = new SsdpOptions { Enabled = true },
            Usb = new UsbOptions { Enabled = false },
            GlobalDeadlineSeconds = 1,
        };
        var reporter = Substitute.For<IDiscoveryReporter>();
        var lifetime = new FakeHostApplicationLifetime();
        var ssdp = new RecordingSsdp(options, reporter, ct => Task.Delay(Timeout.Infinite, ct));
        var usb = new RecordingUsb(options, reporter);
        var gpu = new RecordingGpu(options, reporter);

        var worker = BuildWorker(options, reporter, lifetime, ssdp, usb, gpu);

        await worker.StartAsync(CancellationToken.None);
        (await Task.WhenAny(lifetime.StopRequested, Task.Delay(Slack)))
            .Should().Be(lifetime.StopRequested, "the deadline must break a hung provider so the process still exits");
        await worker.StopAsync(CancellationToken.None);

        ssdp.RunCount.Should().Be(1);
        lifetime.StopApplicationCallCount.Should().Be(1);
    }

    [Fact]
    public async Task Worker_deadline_terminates_even_when_a_provider_ignores_cancellation()
    {
        var options = new DiscoveryHostOptions
        {
            Ssdp = new SsdpOptions { Enabled = true },
            Usb = new UsbOptions { Enabled = false },
            GlobalDeadlineSeconds = 1,
        };
        var reporter = Substitute.For<IDiscoveryReporter>();
        var lifetime = new FakeHostApplicationLifetime();
        var neverCompletes = new TaskCompletionSource<object?>();
        var ssdp = new RecordingSsdp(options, reporter, _ => neverCompletes.Task);
        var usb = new RecordingUsb(options, reporter);
        var gpu = new RecordingGpu(options, reporter);

        var worker = BuildWorker(options, reporter, lifetime, ssdp, usb, gpu);

        await worker.StartAsync(CancellationToken.None);
        (await Task.WhenAny(lifetime.StopRequested, Task.Delay(Slack)))
            .Should().Be(lifetime.StopRequested, "the deadline must terminate the process even if a provider ignores cancellation");
        await worker.StopAsync(CancellationToken.None);

        ssdp.RunCount.Should().Be(1);
        lifetime.StopApplicationCallCount.Should().Be(1);
    }

    private static DiscoveryHostOptions SsdpOnly(int deadlineSeconds) => new()
    {
        Ssdp = new SsdpOptions { Enabled = true },
        Usb = new UsbOptions { Enabled = false },
        Gpu = new GpuOptions { Enabled = false },
        GlobalDeadlineSeconds = deadlineSeconds,
    };

    private static DiscoveryWorker BuildSsdpOnlyWorker(
        DiscoveryHostOptions options,
        IDiscoveryReporter reporter,
        FakeHostApplicationLifetime lifetime,
        CapturingLogger<DiscoveryWorker> logger,
        Func<CancellationToken, Task> ssdpBehavior)
        => BuildWorker(
            options,
            reporter,
            lifetime,
            new RecordingSsdp(options, reporter, ssdpBehavior),
            new RecordingUsb(options, reporter),
            new RecordingGpu(options, reporter),
            logger);

    private const string DeadlineEvent = "discovery.host.deadline:";
    private const string ShutdownEvent = "discovery.host.shutdown:";
    private const string ProviderCancelledEvent = "discovery.host.cancelled:";

    [Fact]
    public async Task Worker_reports_the_deadline_when_a_cooperative_provider_runs_out_of_time()
    {
        var options = SsdpOnly(deadlineSeconds: 1);
        var reporter = Substitute.For<IDiscoveryReporter>();
        var lifetime = new FakeHostApplicationLifetime();
        var logger = new CapturingLogger<DiscoveryWorker>();
        var worker = BuildSsdpOnlyWorker(options, reporter, lifetime, logger, ct => Task.Delay(Timeout.Infinite, ct));

        await worker.StartAsync(CancellationToken.None);
        (await Task.WhenAny(lifetime.StopRequested, Task.Delay(Slack))).Should().Be(lifetime.StopRequested);
        await worker.StopAsync(CancellationToken.None);

        logger.Messages.Should().Contain(m => m.StartsWith(DeadlineEvent));
        logger.Messages.Should().NotContain(m => m.StartsWith(ShutdownEvent));
    }

    [Fact]
    public async Task Worker_reports_the_deadline_when_an_unresponsive_provider_is_orphaned()
    {
        var options = SsdpOnly(deadlineSeconds: 1);
        var reporter = Substitute.For<IDiscoveryReporter>();
        var lifetime = new FakeHostApplicationLifetime();
        var logger = new CapturingLogger<DiscoveryWorker>();
        var neverCompletes = new TaskCompletionSource<object?>();
        var worker = BuildSsdpOnlyWorker(options, reporter, lifetime, logger, _ => neverCompletes.Task);

        await worker.StartAsync(CancellationToken.None);
        (await Task.WhenAny(lifetime.StopRequested, Task.Delay(Slack))).Should().Be(lifetime.StopRequested);
        await worker.StopAsync(CancellationToken.None);

        logger.Messages.Should().Contain(m => m.StartsWith(DeadlineEvent));
        logger.Messages.Should().NotContain(m => m.StartsWith(ShutdownEvent));
    }

    [Fact]
    public async Task Worker_reports_host_shutdown_rather_than_the_deadline_when_the_scan_is_stopped()
    {
        var options = SsdpOnly(deadlineSeconds: 300);
        var reporter = Substitute.For<IDiscoveryReporter>();
        var lifetime = new FakeHostApplicationLifetime();
        var logger = new CapturingLogger<DiscoveryWorker>();
        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = BuildSsdpOnlyWorker(options, reporter, lifetime, logger, ct =>
        {
            running.TrySetResult();
            return Task.Delay(Timeout.Infinite, ct);
        });

        await worker.StartAsync(CancellationToken.None);
        (await Task.WhenAny(running.Task, Task.Delay(Slack))).Should().Be(running.Task);
        await worker.StopAsync(CancellationToken.None);

        logger.Messages.Should().Contain(m => m.StartsWith(ShutdownEvent));
        logger.Messages.Should().NotContain(m => m.StartsWith(DeadlineEvent));
        lifetime.StopApplicationCallCount.Should().Be(1);
    }

    [Fact]
    public async Task Worker_reports_host_shutdown_when_a_stop_orphans_an_unresponsive_provider()
    {
        var options = SsdpOnly(deadlineSeconds: 300);
        var reporter = Substitute.For<IDiscoveryReporter>();
        var lifetime = new FakeHostApplicationLifetime();
        var logger = new CapturingLogger<DiscoveryWorker>();
        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var neverCompletes = new TaskCompletionSource<object?>();
        var worker = BuildSsdpOnlyWorker(options, reporter, lifetime, logger, _ =>
        {
            running.TrySetResult();
            return neverCompletes.Task;
        });

        await worker.StartAsync(CancellationToken.None);
        (await Task.WhenAny(running.Task, Task.Delay(Slack))).Should().Be(running.Task);
        await worker.StopAsync(CancellationToken.None);

        logger.Messages.Should().Contain(m => m.StartsWith(ShutdownEvent));
        logger.Messages.Should().NotContain(m => m.StartsWith(DeadlineEvent));
        lifetime.StopApplicationCallCount.Should().Be(1);
    }

    [Fact]
    public async Task Worker_reports_a_providers_own_cancellation_as_neither_deadline_nor_shutdown()
    {
        var options = SsdpOnly(deadlineSeconds: 300);
        var reporter = Substitute.For<IDiscoveryReporter>();
        var lifetime = new FakeHostApplicationLifetime();
        var logger = new CapturingLogger<DiscoveryWorker>();
        using var providerOwnCancellation = new CancellationTokenSource();
        await providerOwnCancellation.CancelAsync();
        var worker = BuildSsdpOnlyWorker(
            options, reporter, lifetime, logger, _ => Task.FromCanceled(providerOwnCancellation.Token));

        await worker.StartAsync(CancellationToken.None);
        (await Task.WhenAny(lifetime.StopRequested, Task.Delay(Slack))).Should().Be(lifetime.StopRequested);
        await worker.StopAsync(CancellationToken.None);

        logger.Messages.Should().Contain(m => m.StartsWith(ProviderCancelledEvent));
        logger.Messages.Should().NotContain(m => m.StartsWith(DeadlineEvent));
        logger.Messages.Should().NotContain(m => m.StartsWith(ShutdownEvent));
    }
}
