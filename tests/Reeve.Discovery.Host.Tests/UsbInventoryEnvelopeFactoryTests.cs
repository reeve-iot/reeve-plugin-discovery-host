using AwesomeAssertions;
using Reeve.Discovery.Host.Providers;

namespace Reeve.Discovery.Host.Tests;

public sealed class UsbInventoryEnvelopeFactoryTests
{
    private const string Node = "worker-node-3";
    private const string Path = "/dev/serial/by-id/usb-Silicon_Labs_CP2102_USB_to_UART-if00-port0";
    private static readonly DateTimeOffset Observed = new(2026, 7, 14, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Stamps_the_node_and_uses_the_serial_by_id_path()
    {
        var env = UsbInventoryEnvelopeFactory.BuildForSerialDevice(
            Node, Path, vendor: "10c4", product: "ea60",
            manufacturer: "Silicon Labs", productName: "CP2102 USB to UART", observedAtUtc: Observed);

        env.NodeName.Should().Be(Node);
        env.DevicePath.Should().Be(Path);
        env.DeviceKind.Should().Be(UsbInventoryEnvelopeFactory.SerialDeviceKind);
        env.DeviceKind.Should().Be("usb-serial");
        env.ObservedAtUtc.Should().Be(Observed);
    }

    [Fact]
    public void Prefers_a_human_label_from_manufacturer_and_product_name()
    {
        var env = UsbInventoryEnvelopeFactory.BuildForSerialDevice(
            Node, Path, vendor: "10c4", product: "ea60",
            manufacturer: "Silicon Labs", productName: "CP2102 USB to UART", observedAtUtc: Observed);

        env.Label.Should().Be("Silicon Labs CP2102 USB to UART");
    }

    [Fact]
    public void Falls_back_to_vendor_product_label_when_no_human_names()
    {
        var env = UsbInventoryEnvelopeFactory.BuildForSerialDevice(
            Node, Path, vendor: "10c4", product: "ea60",
            manufacturer: null, productName: null, observedAtUtc: Observed);

        env.Label.Should().Be("10c4:ea60");
    }

    [Fact]
    public void Carries_non_sensitive_usb_attributes()
    {
        var env = UsbInventoryEnvelopeFactory.BuildForSerialDevice(
            Node, Path, vendor: "10c4", product: "ea60",
            manufacturer: "Silicon Labs", productName: "CP2102", observedAtUtc: Observed);

        env.Attributes.Should().ContainKey("vendor").WhoseValue.Should().Be("10c4");
        env.Attributes.Should().ContainKey("product").WhoseValue.Should().Be("ea60");
        env.Attributes.Should().ContainKey("manufacturer").WhoseValue.Should().Be("Silicon Labs");
    }

    [Fact]
    public void Two_nodes_same_device_produce_distinct_node_stamps()
    {
        var a = UsbInventoryEnvelopeFactory.BuildForSerialDevice("node-a", Path, "10c4", "ea60", null, null, Observed);
        var b = UsbInventoryEnvelopeFactory.BuildForSerialDevice("node-b", Path, "10c4", "ea60", null, null, Observed);

        a.NodeName.Should().NotBe(b.NodeName);
        a.DevicePath.Should().Be(b.DevicePath);
    }
}
