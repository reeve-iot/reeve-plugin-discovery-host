using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Reeve.Discovery.Host.Providers;

public sealed record RenderNodeStat(int GroupId, string Mode);

public delegate RenderNodeStat? RenderNodeStatReader(string devicePath);

public sealed record RenderNodeIdentity(
    string? Driver, string? VendorId, string? DeviceId, string? PciSlot, string? FirmwareLabel);

public delegate RenderNodeIdentity? RenderNodeIdentityReader(string devicePath);

public partial class GpuDiscoveryProvider
{
    private const string DefaultDriPath = "/dev/dri";
    private const string DefaultDrmClassPath = "/sys/class/drm";
    private const string RenderNodePattern = "renderD*";

    private readonly string? _nodeName;
    private readonly IDiscoveryReporter _reporter;
    private readonly ILogger<GpuDiscoveryProvider> _logger;
    private readonly string _driPath;
    private readonly RenderNodeStatReader _statReader;
    private readonly RenderNodeIdentityReader _identityReader;

    public GpuDiscoveryProvider(
        IOptions<DiscoveryHostOptions> options,
        IDiscoveryReporter reporter,
        ILogger<GpuDiscoveryProvider> logger)
        : this(options, reporter, logger, DefaultDriPath, ReadStatWithCoreutils, ReadIdentityFromSysfs)
    {
    }

    private GpuDiscoveryProvider(
        IOptions<DiscoveryHostOptions> options,
        IDiscoveryReporter reporter,
        ILogger<GpuDiscoveryProvider> logger,
        string driPath,
        RenderNodeStatReader statReader,
        RenderNodeIdentityReader identityReader)
    {
        _nodeName = options.Value.NodeName;
        _reporter = reporter;
        _logger = logger;
        _driPath = driPath;
        _statReader = statReader;
        _identityReader = identityReader;
    }

    public static GpuDiscoveryProvider CreateForTests(
        IOptions<DiscoveryHostOptions> options,
        IDiscoveryReporter reporter,
        ILogger<GpuDiscoveryProvider> logger,
        string driPath,
        RenderNodeStatReader statReader,
        RenderNodeIdentityReader identityReader)
        => new(options, reporter, logger, driPath, statReader, identityReader);

    public static RenderNodeIdentity? ReadIdentityForTests(string drmClassPath, string devicePath)
        => ReadIdentityFrom(drmClassPath, devicePath);

    public virtual async Task RunAsync(CancellationToken ct)
    {
        _logger.LogInformation("GPU scan starting.");

        if (!ct.IsCancellationRequested)
        {
            await ScanAsync(ct);
        }
    }

    private async Task ScanAsync(CancellationToken ct)
    {
        var renderNodes = EnumerateRenderNodes();
        LogRenderNodes(renderNodes.Count, _driPath);

        if (renderNodes.Count == 0 || string.IsNullOrWhiteSpace(_nodeName))
        {
            return;
        }

        foreach (var path in renderNodes)
        {
            if (ct.IsCancellationRequested) break;

            try
            {
                var stat = _statReader(path);
                var identity = _identityReader(path);

                var inventory = GpuInventoryEnvelopeFactory.BuildForRenderNode(
                    nodeName: _nodeName,
                    devicePath: path,
                    groupId: stat?.GroupId,
                    mode: stat?.Mode,
                    identity: identity,
                    observedAtUtc: DateTimeOffset.UtcNow);

                await _reporter.PublishInventoryAsync(inventory, ct);
            }
            catch (Exception ex)
            {
                LogRenderNodeError(ex, path);
            }
        }
    }

    private List<string> EnumerateRenderNodes()
    {
        if (!Directory.Exists(_driPath))
        {
            LogDriMissing(_driPath);
            return [];
        }

        try
        {
            return Directory.EnumerateFiles(_driPath, RenderNodePattern).Order(StringComparer.Ordinal).ToList();
        }
        catch (Exception ex)
        {
            LogEnumerationError(ex, _driPath);
            return [];
        }
    }

    private static RenderNodeIdentity? ReadIdentityFromSysfs(string devicePath)
        => ReadIdentityFrom(DefaultDrmClassPath, devicePath);

    private static RenderNodeIdentity? ReadIdentityFrom(string drmClassPath, string devicePath)
    {
        try
        {
            var deviceDirectory = Path.Combine(drmClassPath, Path.GetFileName(devicePath), "device");
            var ueventPath = Path.Combine(deviceDirectory, "uevent");
            if (!File.Exists(ueventPath)) return null;

            string? driver = null, vendorId = null, deviceId = null, pciSlot = null;

            foreach (var line in File.ReadLines(ueventPath))
            {
                var separator = line.IndexOf('=');
                if (separator <= 0) continue;

                var value = line[(separator + 1)..].Trim();

                switch (line[..separator].Trim())
                {
                    case "DRIVER": driver = NullIfBlank(value); break;
                    case "PCI_SLOT_NAME": pciSlot = NullIfBlank(value); break;
                    case "PCI_ID": (vendorId, deviceId) = SplitPciId(value); break;
                }
            }

            return new RenderNodeIdentity(driver, vendorId, deviceId, pciSlot, ReadFirmwareLabel(deviceDirectory));
        }
        catch
        {
            return null;
        }
    }

    private static (string? VendorId, string? DeviceId) SplitPciId(string value)
    {
        var parts = value.Split(':');
        return parts.Length == 2 && parts[0].Length > 0 && parts[1].Length > 0 ? (parts[0], parts[1]) : (null, null);
    }

    private static string? ReadFirmwareLabel(string deviceDirectory)
    {
        try
        {
            var labelPath = Path.Combine(deviceDirectory, "label");
            return File.Exists(labelPath) ? NullIfBlank(File.ReadAllText(labelPath).Trim()) : null;
        }
        catch
        {
            return null;
        }
    }

    private static string? NullIfBlank(string value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static RenderNodeStat? ReadStatWithCoreutils(string devicePath)
    {
        try
        {
            var startInfo = new ProcessStartInfo("stat")
            {
                ArgumentList = { "-c", "%g %a", devicePath },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };

            using var process = Process.Start(startInfo);
            if (process is null) return null;

            var output = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(5000) || process.ExitCode != 0) return null;

            var parts = output.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2 || !int.TryParse(parts[0], out var groupId)) return null;

            return new RenderNodeStat(groupId, parts[1]);
        }
        catch
        {
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "discovery.gpu.render_nodes: {Count} render node(s) under {Path}")]
    private partial void LogRenderNodes(int count, string path);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Error processing render node at {DevicePath}")]
    private partial void LogRenderNodeError(Exception ex, string devicePath);

    [LoggerMessage(Level = LogLevel.Debug, Message = "{Path} not found; this node has no DRM render devices.")]
    private partial void LogDriMissing(string path);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Error enumerating render nodes under {Path}")]
    private partial void LogEnumerationError(Exception ex, string path);
}
