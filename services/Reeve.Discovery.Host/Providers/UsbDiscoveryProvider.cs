using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Reeve.Discovery.Contracts;

namespace Reeve.Discovery.Host.Providers;

public partial class UsbDiscoveryProvider
{
    private const string DefaultSysUsbDevicesPath = "/sys/bus/usb/devices";
    private const string DefaultSerialByIdPath = "/dev/serial/by-id";

    private readonly string? _nodeName;
    private readonly IDiscoveryReporter _reporter;
    private readonly ILogger<UsbDiscoveryProvider> _logger;
    private readonly string _sysUsbDevicesPath;
    private readonly string _serialByIdPath;

    public UsbDiscoveryProvider(
        IOptions<DiscoveryHostOptions> options,
        IDiscoveryReporter reporter,
        ILogger<UsbDiscoveryProvider> logger)
        : this(options, reporter, logger, DefaultSysUsbDevicesPath, DefaultSerialByIdPath)
    {
    }

    private UsbDiscoveryProvider(
        IOptions<DiscoveryHostOptions> options,
        IDiscoveryReporter reporter,
        ILogger<UsbDiscoveryProvider> logger,
        string sysUsbDevicesPath,
        string serialByIdPath)
    {
        _nodeName = options.Value.NodeName;
        _reporter = reporter;
        _logger = logger;
        _sysUsbDevicesPath = sysUsbDevicesPath;
        _serialByIdPath = serialByIdPath;
    }

    public static UsbDiscoveryProvider CreateForTests(
        IOptions<DiscoveryHostOptions> options,
        IDiscoveryReporter reporter,
        ILogger<UsbDiscoveryProvider> logger,
        string sysUsbDevicesPath,
        string serialByIdPath)
        => new(options, reporter, logger, sysUsbDevicesPath, serialByIdPath);

    public virtual async Task RunAsync(CancellationToken ct)
    {
        _logger.LogInformation("USB scan starting.");

        if (!ct.IsCancellationRequested)
        {
            await ScanAsync(ct);
        }
    }

    private async Task ScanAsync(CancellationToken ct)
    {
        IEnumerable<UsbDeviceInfo> devices;

        if (OperatingSystem.IsLinux())
        {
            devices = WalkLinuxSysfs();
        }
        else
        {
            _logger.LogDebug("USB discovery is not supported on this operating system.");
            return;
        }

        var symlinkMap = BuildSymlinkMap();

        foreach (var device in devices)
        {
            if (ct.IsCancellationRequested) break;

            try
            {
                var identifier = BuildIdentifier(device);
                var symlinks = device.TtyNames
                    .Select(tty => symlinkMap.GetValueOrDefault(tty))
                    .OfType<string>()
                    .ToList();

                var metadata = new Dictionary<string, object?>
                {
                    [EnvelopeMetadataKeys.UsbVendor] = device.Vendor ?? string.Empty,
                    [EnvelopeMetadataKeys.UsbProduct] = device.Product ?? string.Empty,
                    [EnvelopeMetadataKeys.UsbDevPath] = device.DevPath ?? string.Empty
                };

                if (!string.IsNullOrEmpty(device.Manufacturer))
                {
                    metadata[EnvelopeMetadataKeys.UsbManufacturer] = device.Manufacturer;
                }

                if (!string.IsNullOrEmpty(device.ProductName))
                {
                    metadata[EnvelopeMetadataKeys.UsbProductName] = device.ProductName;
                }

                LogDevice(device.Vendor, device.Product, device.Serial, device.DevPath);

                var envelope = new DiscoveryCandidateEnvelope(
                    Type: "usb",
                    Identifier: identifier,
                    Metadata: metadata,
                    ObservedAtUtc: DateTimeOffset.UtcNow);

                await _reporter.PublishAsync(envelope, ct);

                if (string.IsNullOrWhiteSpace(_nodeName))
                {
                    continue;
                }

                foreach (var serialPath in symlinks)
                {
                    var inventory = UsbInventoryEnvelopeFactory.BuildForSerialDevice(
                        nodeName: _nodeName,
                        devicePath: serialPath,
                        vendor: device.Vendor,
                        product: device.Product,
                        manufacturer: device.Manufacturer,
                        productName: device.ProductName,
                        observedAtUtc: DateTimeOffset.UtcNow);

                    await _reporter.PublishInventoryAsync(inventory, ct);
                }
            }
            catch (Exception ex)
            {
                LogDeviceError(ex, device.DevPath);
            }
        }
    }

    private static string BuildIdentifier(UsbDeviceInfo device)
    {
        var vendor = device.Vendor ?? "0000";
        var product = device.Product ?? "0000";

        if (!string.IsNullOrWhiteSpace(device.Serial))
        {
            return $"{vendor}:{product}:{device.Serial}";
        }

        var devPath = device.DevPath ?? "unknown";
        return $"{vendor}:{product}:{devPath}";
    }

    private IEnumerable<UsbDeviceInfo> WalkLinuxSysfs()
    {
        if (!Directory.Exists(_sysUsbDevicesPath))
        {
            LogSysfsMissing(_sysUsbDevicesPath);
            yield break;
        }

        foreach (var deviceDir in Directory.EnumerateDirectories(_sysUsbDevicesPath))
        {
            var dirName = Path.GetFileName(deviceDir);
            if (dirName.Contains(':') || dirName.StartsWith("usb", StringComparison.Ordinal))
            {
                continue;
            }

            var vendor = ReadSysfsFile(deviceDir, "idVendor");
            var product = ReadSysfsFile(deviceDir, "idProduct");

            if (string.IsNullOrEmpty(vendor) || string.IsNullOrEmpty(product))
            {
                continue;
            }

            yield return new UsbDeviceInfo(
                Vendor: vendor,
                Product: product,
                Serial: ReadDeviceString(deviceDir, "serial"),
                Manufacturer: ReadDeviceString(deviceDir, "manufacturer"),
                ProductName: ReadDeviceString(deviceDir, "product"),
                DevPath: dirName,
                TtyNames: ReadTtyNames(deviceDir, dirName));
        }
    }

    private static string[] ReadTtyNames(string deviceDir, string dirName)
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var interfaceDir in EnumerateDirectoriesOrNone(deviceDir, dirName + ":*"))
        {
            foreach (var child in EnumerateDirectoriesOrNone(interfaceDir, "tty*"))
            {
                var childName = Path.GetFileName(child);
                if (childName != "tty")
                {
                    names.Add(childName);
                    continue;
                }

                foreach (var classDevice in EnumerateDirectoriesOrNone(child, "*"))
                {
                    names.Add(Path.GetFileName(classDevice));
                }
            }
        }

        return names.ToArray();
    }

    private static string[] EnumerateDirectoriesOrNone(string dir, string pattern)
    {
        try
        {
            return Directory.GetDirectories(dir, pattern);
        }
        catch
        {
            return [];
        }
    }

    private static string? ReadSysfsFile(string dir, string filename)
    {
        var path = Path.Combine(dir, filename);
        try
        {
            if (!File.Exists(path)) return null;
            return File.ReadAllText(path).Trim();
        }
        catch
        {
            return null;
        }
    }

    internal const int MaxDeviceStringLength = 256;

    // The serial, manufacturer and product strings come from the device's own descriptors, so whoever plugs a device
    // in chooses them. A string with control or invisible formatting characters, or of unreasonable length, is
    // treated as absent rather than passed on to the logs and the backend.
    private static string? ReadDeviceString(string dir, string filename)
    {
        var value = ReadSysfsFile(dir, filename);
        return value is not null && DeviceText.IsSafe(value, MaxDeviceStringLength) ? value : null;
    }

    private Dictionary<string, string> BuildSymlinkMap()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (!Directory.Exists(_serialByIdPath)) return map;

        try
        {
            foreach (var symlink in Directory.EnumerateFiles(_serialByIdPath))
            {
                try
                {
                    var target = File.ResolveLinkTarget(symlink, returnFinalTarget: false);
                    if (target != null)
                    {
                        var resolved = Path.GetFullPath(Path.Combine(_serialByIdPath, target.FullName));
                        var ttyName = Path.GetFileName(resolved);
                        map.TryAdd(ttyName, symlink);
                    }
                }
                catch (Exception ex)
                {
                    LogSymlinkError(ex, symlink);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Error building /dev/serial/by-id symlink map");
        }

        return map;
    }

    private sealed record UsbDeviceInfo(
        string? Vendor,
        string? Product,
        string? Serial,
        string? Manufacturer,
        string? ProductName,
        string? DevPath,
        IReadOnlyList<string> TtyNames);

    [LoggerMessage(Level = LogLevel.Debug, Message = "USB device: vendor={Vendor} product={Product} serial={Serial} devpath={DevPath}")]
    private partial void LogDevice(string? vendor, string? product, string? serial, string? devPath);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Error processing USB device at {DevPath}")]
    private partial void LogDeviceError(Exception ex, string? devPath);

    [LoggerMessage(Level = LogLevel.Debug, Message = "sysfs path {Path} not found; USB discovery will return no candidates.")]
    private partial void LogSysfsMissing(string path);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Error resolving the symlink {Symlink}")]
    private partial void LogSymlinkError(Exception ex, string symlink);
}
