using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Reeve.Discovery.Host.Providers;

namespace Reeve.Discovery.Host;

public sealed partial class DiscoveryWorker : BackgroundService
{
    private readonly DiscoveryHostOptions _options;
    private readonly IDiscoveryReporter _reporter;
    private readonly SsdpDiscoveryProvider _ssdpProvider;
    private readonly UsbDiscoveryProvider _usbProvider;
    private readonly GpuDiscoveryProvider _gpuProvider;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly ILogger<DiscoveryWorker> _logger;

    public DiscoveryWorker(
        IOptions<DiscoveryHostOptions> options,
        IDiscoveryReporter reporter,
        SsdpDiscoveryProvider ssdpProvider,
        UsbDiscoveryProvider usbProvider,
        GpuDiscoveryProvider gpuProvider,
        IHostApplicationLifetime lifetime,
        ILogger<DiscoveryWorker> logger)
    {
        _options = options.Value;
        _reporter = reporter;
        _ssdpProvider = ssdpProvider;
        _usbProvider = usbProvider;
        _gpuProvider = gpuProvider;
        _lifetime = lifetime;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await _reporter.EnsureStartedAsync(stoppingToken);

            LogStarted(_options.Ssdp.Enabled, _options.Usb.Enabled, _options.Gpu.Enabled, _options.GlobalDeadlineSeconds);

            using var deadlineCts = new CancellationTokenSource(TimeSpan.FromSeconds(Math.Max(1, _options.GlobalDeadlineSeconds)));
            using var runCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, deadlineCts.Token);
            var runToken = runCts.Token;

            var tasks = new List<Task>();

            if (_options.Ssdp.Enabled)
            {
                tasks.Add(Task.Run(() => _ssdpProvider.RunAsync(runToken), runToken));
            }

            if (_options.Usb.Enabled)
            {
                tasks.Add(Task.Run(() => _usbProvider.RunAsync(runToken), runToken));
            }

            if (_options.Gpu.Enabled)
            {
                tasks.Add(Task.Run(() => _gpuProvider.RunAsync(runToken), runToken));
            }

            if (tasks.Count == 0)
            {
                _logger.LogWarning("No discovery providers are enabled. Check configuration under Discovery:Host.");
            }
            else
            {
                var allProviders = Task.WhenAll(tasks);
                var runCancelled = Task.Delay(Timeout.Infinite, runToken);
                var winner = await Task.WhenAny(allProviders, runCancelled);

                var deadlineFired = deadlineCts.IsCancellationRequested;
                var shutdownRequested = stoppingToken.IsCancellationRequested;

                if (winner == allProviders)
                {
                    try
                    {
                        await allProviders;
                    }
                    catch (OperationCanceledException)
                    {
                        LogRunCutShort(deadlineFired, shutdownRequested, orphanedProvider: false);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "An unhandled exception occurred in a discovery provider task.");
                    }
                }
                else
                {
                    _ = allProviders.ContinueWith(
                        static t => { _ = t.Exception; },
                        CancellationToken.None,
                        TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default);
                    LogRunCutShort(deadlineFired, shutdownRequested, orphanedProvider: true);
                }
            }

            _logger.LogInformation("discovery.host.finished");
        }
        finally
        {
            _lifetime.StopApplication();
        }
    }

    private void LogRunCutShort(bool deadlineFired, bool shutdownRequested, bool orphanedProvider)
    {
        var orphan = orphanedProvider ? "a provider did not observe cancellation and was orphaned; " : string.Empty;

        if (deadlineFired)
        {
            _logger.LogWarning(
                "discovery.host.deadline: global scan deadline reached; {Orphan}terminating with partial results",
                orphan);
        }
        else if (shutdownRequested)
        {
            _logger.LogWarning(
                "discovery.host.shutdown: scan cut short by host shutdown; {Orphan}terminating with partial results",
                orphan);
        }
        else
        {
            _logger.LogWarning(
                "discovery.host.cancelled: a provider reported cancellation of its own; {Orphan}terminating with partial results",
                orphan);
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("discovery.host.stopped");
        await base.StopAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "discovery.host.started: SSDP={Ssdp} USB={Usb} GPU={Gpu} Deadline={Deadline}s")]
    private partial void LogStarted(bool ssdp, bool usb, bool gpu, int deadline);
}
