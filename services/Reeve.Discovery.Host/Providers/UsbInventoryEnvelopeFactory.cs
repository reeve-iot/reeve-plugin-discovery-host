using Reeve.Discovery.Contracts;

namespace Reeve.Discovery.Host.Providers;

public static class UsbInventoryEnvelopeFactory
{
    public const string SerialDeviceKind = "usb-serial";

    public static HardwareInventoryEnvelope BuildForSerialDevice(
        string nodeName,
        string devicePath,
        string? vendor,
        string? product,
        string? manufacturer,
        string? productName,
        DateTimeOffset observedAtUtc)
    {
        var attributes = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(vendor)) attributes[EnvelopeMetadataKeys.UsbVendor] = vendor;
        if (!string.IsNullOrWhiteSpace(product)) attributes[EnvelopeMetadataKeys.UsbProduct] = product;
        if (!string.IsNullOrWhiteSpace(manufacturer)) attributes[EnvelopeMetadataKeys.UsbManufacturer] = manufacturer;
        if (!string.IsNullOrWhiteSpace(productName)) attributes[EnvelopeMetadataKeys.UsbProductName] = productName;

        return new HardwareInventoryEnvelope(
            NodeName: nodeName,
            DeviceKind: SerialDeviceKind,
            DevicePath: devicePath,
            Label: BuildLabel(manufacturer, productName, vendor, product),
            Attributes: attributes,
            ObservedAtUtc: observedAtUtc);
    }

    private static string? BuildLabel(string? manufacturer, string? productName, string? vendor, string? product)
    {
        var human = string.Join(' ', new[] { manufacturer, productName }
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!.Trim()));

        if (!string.IsNullOrWhiteSpace(human))
        {
            return human;
        }

        if (!string.IsNullOrWhiteSpace(vendor) || !string.IsNullOrWhiteSpace(product))
        {
            return $"{vendor ?? "0000"}:{product ?? "0000"}";
        }

        return null;
    }
}
