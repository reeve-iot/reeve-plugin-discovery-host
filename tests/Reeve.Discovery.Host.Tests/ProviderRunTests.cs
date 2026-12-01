using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Reeve.Discovery.Contracts;
using Reeve.Discovery.Host.Providers;

namespace Reeve.Discovery.Host.Tests;

public sealed class ProviderRunTests
{
    private static readonly TimeSpan Slack = TimeSpan.FromSeconds(15);

    [Fact]
    public async Task Ssdp_RunAsync_returns_after_bounded_rounds()
    {
        var options = new DiscoveryHostOptions
        {
            Ssdp = new SsdpOptions
            {
                Enabled = true,
                Rounds = 2,
                ResponseTimeoutMs = 50,
                ServiceTargets = ["ssdp:all"],
            },
        };
        var reporter = Substitute.For<IDiscoveryReporter>();
        var provider = new SsdpDiscoveryProvider(
            Options.Create(options), reporter, NullLogger<SsdpDiscoveryProvider>.Instance);

        var run = provider.RunAsync(CancellationToken.None);

        (await Task.WhenAny(run, Task.Delay(Slack)))
            .Should().Be(run, "the SSDP scan returns after its configured rounds");
        await run;
    }

    [Fact]
    public async Task Usb_RunAsync_returns_after_single_pass()
    {
        var options = new DiscoveryHostOptions { Usb = new UsbOptions { Enabled = true } };
        var reporter = Substitute.For<IDiscoveryReporter>();
        var provider = new UsbDiscoveryProvider(
            Options.Create(options), reporter, NullLogger<UsbDiscoveryProvider>.Instance);

        var run = provider.RunAsync(CancellationToken.None);

        (await Task.WhenAny(run, Task.Delay(Slack)))
            .Should().Be(run, "the USB scan returns after one sysfs pass");
        await run;
    }

    [Fact]
    public async Task Usb_publishes_the_serial_inventory_of_each_tty_found_under_the_usb_device()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var fake = new FakeSysfs();
        const string nodeName = "worker-node-7";
        var options = new DiscoveryHostOptions
        {
            Usb = new UsbOptions { Enabled = true },
            NodeName = nodeName,
        };
        var reporter = Substitute.For<IDiscoveryReporter>();
        var provider = UsbDiscoveryProvider.CreateForTests(
            Options.Create(options), reporter, NullLogger<UsbDiscoveryProvider>.Instance,
            sysUsbDevicesPath: fake.SysUsbDevicesPath, serialByIdPath: fake.SerialByIdPath);

        await provider.RunAsync(CancellationToken.None);

        var inventory = reporter.ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(IDiscoveryReporter.PublishInventoryAsync))
            .Select(c => (HardwareInventoryEnvelope)c.GetArguments()[0]!)
            .ToList();
        inventory.Should().NotBeEmpty().And.OnlyContain(e => e.NodeName == nodeName);
        inventory.Select(e => e.DevicePath).Should().BeEquivalentTo(fake.UsbSerialSymlink, fake.CdcAcmSymlink);
    }

    [Fact]
    public async Task Usb_identifier_is_vendor_product_and_serial_or_the_sysfs_directory_name_without_one()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var fake = new FakeSysfs();
        var reporter = Substitute.For<IDiscoveryReporter>();
        var provider = UsbDiscoveryProvider.CreateForTests(
            Options.Create(new DiscoveryHostOptions()), reporter, NullLogger<UsbDiscoveryProvider>.Instance,
            sysUsbDevicesPath: fake.SysUsbDevicesPath, serialByIdPath: fake.SerialByIdPath);

        await provider.RunAsync(CancellationToken.None);

        var identifiers = reporter.ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(IDiscoveryReporter.PublishAsync))
            .Select(c => ((DiscoveryCandidateEnvelope)c.GetArguments()[0]!).Identifier)
            .ToList();
        identifiers.Should().BeEquivalentTo("1cf1:0030:DE2613415", "10c4:ea60:0001", "05e3:0610:1-1");
    }

    [Fact]
    public async Task Usb_device_strings_with_control_or_formatting_characters_or_of_unreasonable_length_are_treated_as_absent()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "usb-sysfs-" + Guid.NewGuid().ToString("N"));
        try
        {
            var devices = Path.Combine(root, "devices");
            var dir = Path.Combine(devices, "1-4");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "idVendor"), "dead\n");
            File.WriteAllText(Path.Combine(dir, "idProduct"), "beef\n");
            File.WriteAllText(Path.Combine(dir, "serial"), "ABC\u001b[2J123\n");
            File.WriteAllText(Path.Combine(dir, "manufacturer"), "Evil\u202eLabs\n");
            File.WriteAllText(Path.Combine(dir, "product"), new string('p', UsbDiscoveryProvider.MaxDeviceStringLength + 1) + "\n");

            var reporter = Substitute.For<IDiscoveryReporter>();
            var provider = UsbDiscoveryProvider.CreateForTests(
                Options.Create(new DiscoveryHostOptions()), reporter, NullLogger<UsbDiscoveryProvider>.Instance,
                sysUsbDevicesPath: devices, serialByIdPath: Path.Combine(root, "by-id"));

            await provider.RunAsync(CancellationToken.None);

            var envelope = reporter.ReceivedCalls()
                .Where(c => c.GetMethodInfo().Name == nameof(IDiscoveryReporter.PublishAsync))
                .Select(c => (DiscoveryCandidateEnvelope)c.GetArguments()[0]!)
                .Should().ContainSingle().Subject;
            envelope.Identifier.Should().Be("dead:beef:1-4");
            envelope.Metadata.Should().NotContainKey(EnvelopeMetadataKeys.UsbManufacturer);
            envelope.Metadata.Should().NotContainKey(EnvelopeMetadataKeys.UsbProductName);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class FakeSysfs : IDisposable
    {
        private readonly string _root;
        public string SysUsbDevicesPath { get; }
        public string SerialByIdPath { get; }
        public string UsbSerialSymlink { get; }
        public string CdcAcmSymlink { get; }

        public FakeSysfs()
        {
            _root = Path.Combine(Path.GetTempPath(), "usb-sysfs-" + Guid.NewGuid().ToString("N"));
            SysUsbDevicesPath = Path.Combine(_root, "sys", "bus", "usb", "devices");
            SerialByIdPath = Path.Combine(_root, "dev", "serial", "by-id");
            Directory.CreateDirectory(SerialByIdPath);

            UsbDevice("usb1", "1d6b", "0002", null, "Linux Foundation", "xHCI Host Controller");
            UsbDevice("1-1", "05e3", "0610", null, "GenesysLogic", "USB2.0 Hub");
            Directory.CreateDirectory(Path.Combine(SysUsbDevicesPath, "1-1:1.0"));

            var cp2102 = UsbDevice("1-1.2", "10c4", "ea60", "0001", "Silicon Labs", "CP2102 USB to UART Bridge Controller");
            Directory.CreateDirectory(Path.Combine(cp2102, "1-1.2:1.0", "ttyUSB0", "tty", "ttyUSB0"));
            Directory.CreateDirectory(Path.Combine(SysUsbDevicesPath, "1-1.2:1.0"));

            var acm = UsbDevice("1-1.3", "1cf1", "0030", "DE2613415", "dresden elektronik ingenieurtechnik GmbH", "ConBee II");
            Directory.CreateDirectory(Path.Combine(acm, "1-1.3:1.0", "tty", "ttyACM0"));
            Directory.CreateDirectory(Path.Combine(acm, "1-1.3:1.1"));

            UsbSerialSymlink = SerialLink("usb-Silicon_Labs_CP2102_USB_to_UART_Bridge_Controller_0001-if00-port0", "ttyUSB0");
            CdcAcmSymlink = SerialLink("usb-dresden_elektronik_ingenieurtechnik_GmbH_ConBee_II_DE2613415-if00", "ttyACM0");
        }

        private string UsbDevice(string name, string vendor, string product, string? serial, string manufacturer, string productName)
        {
            var dir = Path.Combine(SysUsbDevicesPath, name);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "idVendor"), vendor + "\n");
            File.WriteAllText(Path.Combine(dir, "idProduct"), product + "\n");
            if (serial is not null) File.WriteAllText(Path.Combine(dir, "serial"), serial + "\n");
            File.WriteAllText(Path.Combine(dir, "manufacturer"), manufacturer + "\n");
            File.WriteAllText(Path.Combine(dir, "product"), productName + "\n");
            return dir;
        }

        private string SerialLink(string linkName, string tty)
        {
            var link = Path.Combine(SerialByIdPath, linkName);
            File.CreateSymbolicLink(link, Path.Combine("..", "..", tty));
            return link;
        }

        public void Dispose()
        {
            try { Directory.Delete(_root, recursive: true); } catch { }
        }
    }
}
