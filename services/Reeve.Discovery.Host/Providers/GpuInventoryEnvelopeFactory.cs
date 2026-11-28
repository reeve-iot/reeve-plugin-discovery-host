using Reeve.Discovery.Contracts;

namespace Reeve.Discovery.Host.Providers;

public static class GpuInventoryEnvelopeFactory
{
    public const string RenderDeviceKind = "gpu-render";

    public const string GroupIdAttribute = "gid";

    public const string ModeAttribute = "mode";

    public const string DriverAttribute = "driver";
    public const string VendorIdAttribute = "vendorId";
    public const string DeviceIdAttribute = "deviceId";
    public const string PciSlotAttribute = "pciSlot";

    private static readonly Dictionary<string, string> VendorNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["8086"] = "Intel",
        ["1002"] = "AMD",
        ["10de"] = "NVIDIA",
    };

    public static HardwareInventoryEnvelope BuildForRenderNode(
        string nodeName,
        string devicePath,
        int? groupId,
        string? mode,
        RenderNodeIdentity? identity,
        DateTimeOffset observedAtUtc)
    {
        var attributes = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (groupId is > 0) attributes[GroupIdAttribute] = groupId.Value;
        if (!string.IsNullOrWhiteSpace(mode)) attributes[ModeAttribute] = mode;
        if (!string.IsNullOrWhiteSpace(identity?.Driver)) attributes[DriverAttribute] = identity.Driver;
        if (!string.IsNullOrWhiteSpace(identity?.VendorId)) attributes[VendorIdAttribute] = identity.VendorId;
        if (!string.IsNullOrWhiteSpace(identity?.DeviceId)) attributes[DeviceIdAttribute] = identity.DeviceId;
        if (!string.IsNullOrWhiteSpace(identity?.PciSlot)) attributes[PciSlotAttribute] = identity.PciSlot;

        return new HardwareInventoryEnvelope(
            NodeName: nodeName,
            DeviceKind: RenderDeviceKind,
            DevicePath: devicePath,
            Label: BuildLabel(devicePath, identity),
            Attributes: attributes,
            ObservedAtUtc: observedAtUtc);
    }

    private static string BuildLabel(string devicePath, RenderNodeIdentity? identity)
    {
        var core = string.Join(' ', new[] { VendorName(identity?.VendorId), identity?.Driver?.Trim(), PciId(identity) }
            .Where(part => !string.IsNullOrWhiteSpace(part)));

        var firmwareLabel = identity?.FirmwareLabel?.Trim();

        if (core.Length > 0 && !string.IsNullOrWhiteSpace(firmwareLabel)) return $"{core} — {firmwareLabel}";
        if (core.Length > 0 && !string.IsNullOrWhiteSpace(identity?.PciSlot)) return $"{core} @ {identity.PciSlot.Trim()}";
        if (core.Length > 0) return core;
        if (!string.IsNullOrWhiteSpace(firmwareLabel)) return firmwareLabel;

        return Path.GetFileName(devicePath);
    }

    private static string? VendorName(string? vendorId)
        => string.IsNullOrWhiteSpace(vendorId)
            ? null
            : VendorNames.GetValueOrDefault(vendorId.Trim(), vendorId.Trim());

    private static string? PciId(RenderNodeIdentity? identity)
        => !string.IsNullOrWhiteSpace(identity?.VendorId) && !string.IsNullOrWhiteSpace(identity.DeviceId)
            ? $"{identity.VendorId.Trim()}:{identity.DeviceId.Trim()}"
            : null;
}
