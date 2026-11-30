using AwesomeAssertions;
using Reeve.Discovery.Host.Providers;

namespace Reeve.Discovery.Host.Tests;

public sealed class RenderNodeIdentityReaderTests
{
    private const string Uevent = """
        DRIVER=i915
        PCI_CLASS=30000
        PCI_ID=8086:46A6
        PCI_SUBSYS_ID=0000:0000
        PCI_SLOT_NAME=0000:00:02.0
        MODALIAS=pci:v00008086d000046A6sv00000000sd00000000bc03sc00i00
        """;

    [Fact]
    public void Reads_driver_vendor_device_and_slot_out_of_the_uevent()
    {
        using var drm = new FakeDrm("renderD128", Uevent);

        var identity = GpuDiscoveryProvider.ReadIdentityForTests(drm.Path, "/dev/dri/renderD128");

        identity.Should().Be(new RenderNodeIdentity("i915", "8086", "46A6", "0000:00:02.0", null));
    }

    [Fact]
    public void Reads_the_firmware_slot_label_when_the_platform_publishes_one()
    {
        using var drm = new FakeDrm("renderD128", Uevent, firmwareLabel: "Onboard - Video\n");

        var identity = GpuDiscoveryProvider.ReadIdentityForTests(drm.Path, "/dev/dri/renderD128");

        identity!.FirmwareLabel.Should().Be("Onboard - Video");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n")]
    public void Treats_a_blank_firmware_label_as_absent(string contents)
    {
        using var drm = new FakeDrm("renderD128", Uevent, firmwareLabel: contents);

        var identity = GpuDiscoveryProvider.ReadIdentityForTests(drm.Path, "/dev/dri/renderD128");

        identity!.FirmwareLabel.Should().BeNull();
    }

    [Fact]
    public void An_add_in_card_with_no_label_file_still_reports_its_pci_identity()
    {
        using var drm = new FakeDrm("renderD129", "DRIVER=i915\nPCI_ID=8086:56A6\nPCI_SLOT_NAME=0000:03:00.0\n");

        var identity = GpuDiscoveryProvider.ReadIdentityForTests(drm.Path, "/dev/dri/renderD129");

        identity.Should().Be(new RenderNodeIdentity("i915", "8086", "56A6", "0000:03:00.0", null));
    }

    [Fact]
    public void Ignores_unknown_keys_blank_lines_and_lines_carrying_no_equals_sign()
    {
        using var drm = new FakeDrm("renderD128", "\nSOMETHING_ELSE=x\n\ngarbage line\nDRIVER=amdgpu\n\n");

        var identity = GpuDiscoveryProvider.ReadIdentityForTests(drm.Path, "/dev/dri/renderD128");

        identity.Should().Be(new RenderNodeIdentity("amdgpu", null, null, null, null));
    }

    [Fact]
    public void Tolerates_crlf_line_endings()
    {
        using var drm = new FakeDrm("renderD128", "DRIVER=i915\r\nPCI_ID=8086:46A6\r\nPCI_SLOT_NAME=0000:00:02.0\r\n");

        var identity = GpuDiscoveryProvider.ReadIdentityForTests(drm.Path, "/dev/dri/renderD128");

        identity.Should().Be(new RenderNodeIdentity("i915", "8086", "46A6", "0000:00:02.0", null));
    }

    [Theory]
    [InlineData("8086")]
    [InlineData("8086:")]
    [InlineData(":46A6")]
    [InlineData("8086:46A6:extra")]
    public void Drops_both_halves_of_a_malformed_pci_id_rather_than_half_parsing_it(string pciId)
    {
        using var drm = new FakeDrm("renderD128", $"DRIVER=i915\nPCI_ID={pciId}\nPCI_SLOT_NAME=0000:00:02.0\n");

        var identity = GpuDiscoveryProvider.ReadIdentityForTests(drm.Path, "/dev/dri/renderD128");

        identity!.VendorId.Should().BeNull();
        identity.DeviceId.Should().BeNull();
        identity.Driver.Should().Be("i915");
    }

    [Fact]
    public void Reports_nothing_when_the_node_has_no_sysfs_entry_at_all()
    {
        using var drm = new FakeDrm("renderD128", Uevent);

        var identity = GpuDiscoveryProvider.ReadIdentityForTests(drm.Path, "/dev/dri/renderD200");

        identity.Should().BeNull();
    }

    private sealed class FakeDrm : IDisposable
    {
        public string Path { get; }

        public FakeDrm(string nodeName, string uevent, string? firmwareLabel = null)
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gpu-drm-" + Guid.NewGuid().ToString("N"));
            var device = System.IO.Path.Combine(Path, nodeName, "device");
            Directory.CreateDirectory(device);
            File.WriteAllText(System.IO.Path.Combine(device, "uevent"), uevent);
            if (firmwareLabel is not null)
            {
                File.WriteAllText(System.IO.Path.Combine(device, "label"), firmwareLabel);
            }
        }

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); } catch { }
        }
    }
}
