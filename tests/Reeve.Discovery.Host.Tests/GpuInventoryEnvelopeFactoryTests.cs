using AwesomeAssertions;
using Reeve.Discovery.Host.Providers;

namespace Reeve.Discovery.Host.Tests;

public sealed class GpuInventoryEnvelopeFactoryTests
{
    private const string Node = "worker-node-3";
    private const string RenderPath = "/dev/dri/renderD128";
    private static readonly DateTimeOffset Observed = new(2026, 7, 14, 12, 0, 0, TimeSpan.Zero);

    private static readonly RenderNodeIdentity Igpu =
        new("i915", "8086", "46A6", "0000:00:02.0", "Onboard - Video");

    private static readonly RenderNodeIdentity Arc =
        new("i915", "8086", "56A6", "0000:03:00.0", null);

    [Fact]
    public void Stamps_the_node_and_the_full_render_node_path()
    {
        var env = GpuInventoryEnvelopeFactory.BuildForRenderNode(Node, RenderPath, groupId: 993, mode: "660", identity: null, Observed);

        env.NodeName.Should().Be(Node);
        env.DevicePath.Should().Be(RenderPath);
        env.ObservedAtUtc.Should().Be(Observed);
    }

    [Fact]
    public void Publishes_the_device_kind_the_backend_matches_on()
    {
        var env = GpuInventoryEnvelopeFactory.BuildForRenderNode(Node, RenderPath, groupId: 993, mode: "660", identity: null, Observed);

        env.DeviceKind.Should().Be("gpu-render");
    }

    [Fact]
    public void Publishes_the_owning_group_under_the_attribute_key_the_backend_reads()
    {
        var env = GpuInventoryEnvelopeFactory.BuildForRenderNode(Node, RenderPath, groupId: 993, mode: "660", identity: null, Observed);

        env.Attributes.Should().ContainKey("gid").WhoseValue.Should().Be(993);
    }

    [Fact]
    public void Omits_the_group_attribute_entirely_when_the_gid_is_unknown()
    {
        var env = GpuInventoryEnvelopeFactory.BuildForRenderNode(Node, RenderPath, groupId: null, mode: null, identity: null, Observed);

        env.Attributes.Should().NotContainKey("gid");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Omits_a_non_positive_group_id_rather_than_granting_root(int groupId)
    {
        var env = GpuInventoryEnvelopeFactory.BuildForRenderNode(Node, RenderPath, groupId, mode: "660", identity: null, Observed);

        env.Attributes.Should().NotContainKey("gid");
    }

    [Fact]
    public void Labels_the_device_with_its_basename_when_no_identity_is_readable()
    {
        var env = GpuInventoryEnvelopeFactory.BuildForRenderNode(Node, "/dev/dri/renderD129", groupId: 993, mode: "660", identity: null, Observed);

        env.Label.Should().Be("renderD129");
    }

    [Fact]
    public void Adds_no_identity_attributes_and_leaves_the_group_and_mode_alone_when_identity_is_unreadable()
    {
        var env = GpuInventoryEnvelopeFactory.BuildForRenderNode(Node, RenderPath, groupId: 993, mode: "660", identity: null, Observed);

        env.Attributes.Should().NotContainKeys("driver", "vendorId", "deviceId", "pciSlot");
        env.Attributes.Should().ContainKey("gid").WhoseValue.Should().Be(993);
        env.Attributes.Should().ContainKey("mode").WhoseValue.Should().Be("660");
    }

    [Fact]
    public void Carries_the_octal_mode_when_known_and_omits_it_otherwise()
    {
        GpuInventoryEnvelopeFactory.BuildForRenderNode(Node, RenderPath, 993, "660", identity: null, Observed)
            .Attributes.Should().ContainKey("mode").WhoseValue.Should().Be("660");

        GpuInventoryEnvelopeFactory.BuildForRenderNode(Node, RenderPath, 993, null, identity: null, Observed)
            .Attributes.Should().NotContainKey("mode");
    }

    [Fact]
    public void Two_nodes_with_the_same_render_node_produce_distinct_node_stamps()
    {
        var a = GpuInventoryEnvelopeFactory.BuildForRenderNode("node-a", RenderPath, 993, "660", identity: null, Observed);
        var b = GpuInventoryEnvelopeFactory.BuildForRenderNode("node-b", RenderPath, 993, "660", identity: null, Observed);

        a.NodeName.Should().NotBe(b.NodeName);
        a.DevicePath.Should().Be(b.DevicePath);
    }

    [Fact]
    public void Names_the_vendor_the_driver_the_pci_id_and_the_firmware_label()
    {
        var env = GpuInventoryEnvelopeFactory.BuildForRenderNode(Node, RenderPath, 993, "660", Igpu, Observed);

        env.Label.Should().Be("Intel i915 8086:46A6 — Onboard - Video");
    }

    [Fact]
    public void Names_the_pci_slot_instead_when_firmware_supplies_no_label()
    {
        var env = GpuInventoryEnvelopeFactory.BuildForRenderNode(Node, RenderPath, 993, "660", Arc, Observed);

        env.Label.Should().Be("Intel i915 8086:56A6 @ 0000:03:00.0");
    }

    [Fact]
    public void Discriminates_an_add_in_card_from_the_igpu_that_shares_its_vendor_and_driver()
    {
        var onboard = GpuInventoryEnvelopeFactory.BuildForRenderNode(Node, "/dev/dri/renderD128", 993, "660", Igpu, Observed);
        var addIn = GpuInventoryEnvelopeFactory.BuildForRenderNode(Node, "/dev/dri/renderD129", 993, "660", Arc, Observed);

        addIn.Label.Should().NotBe(onboard.Label);
    }

    [Fact]
    public void Discriminates_two_identical_cards_by_the_slot_they_sit_in()
    {
        var slot3 = new RenderNodeIdentity("i915", "8086", "56A6", "0000:03:00.0", null);
        var slot4 = new RenderNodeIdentity("i915", "8086", "56A6", "0000:04:00.0", null);

        var a = GpuInventoryEnvelopeFactory.BuildForRenderNode(Node, "/dev/dri/renderD128", 993, "660", slot3, Observed);
        var b = GpuInventoryEnvelopeFactory.BuildForRenderNode(Node, "/dev/dri/renderD129", 993, "660", slot4, Observed);

        a.Label.Should().NotBe(b.Label);
    }

    [Theory]
    [InlineData("8086", "Intel")]
    [InlineData("1002", "AMD")]
    [InlineData("10de", "NVIDIA")]
    [InlineData("10DE", "NVIDIA")]
    public void Resolves_the_three_known_vendor_ids_case_insensitively(string vendorId, string vendorName)
    {
        var identity = new RenderNodeIdentity("drv", vendorId, "1234", "0000:03:00.0", null);

        var env = GpuInventoryEnvelopeFactory.BuildForRenderNode(Node, RenderPath, 993, "660", identity, Observed);

        env.Label.Should().StartWith(vendorName + " drv ");
    }

    [Fact]
    public void Shows_an_unknown_vendor_id_raw_rather_than_guessing_a_vendor_name()
    {
        var identity = new RenderNodeIdentity("drv", "abcd", "1234", "0000:03:00.0", null);

        var env = GpuInventoryEnvelopeFactory.BuildForRenderNode(Node, RenderPath, 993, "660", identity, Observed);

        env.Label.Should().Be("abcd drv abcd:1234 @ 0000:03:00.0");
    }

    [Fact]
    public void Keeps_the_driver_when_a_malformed_pci_id_left_vendor_and_device_unknown()
    {
        var identity = new RenderNodeIdentity("i915", null, null, "0000:03:00.0", null);

        var env = GpuInventoryEnvelopeFactory.BuildForRenderNode(Node, RenderPath, 993, "660", identity, Observed);

        env.Label.Should().Be("i915 @ 0000:03:00.0");
        env.Attributes.Should().ContainKey("driver").WhoseValue.Should().Be("i915");
        env.Attributes.Should().NotContainKeys("vendorId", "deviceId");
    }

    [Fact]
    public void Falls_back_to_the_basename_when_the_identity_carries_nothing_usable()
    {
        var identity = new RenderNodeIdentity(null, null, null, null, null);

        var env = GpuInventoryEnvelopeFactory.BuildForRenderNode(Node, "/dev/dri/renderD130", 993, "660", identity, Observed);

        env.Label.Should().Be("renderD130");
    }

    [Fact]
    public void Carries_the_driver_vendor_device_and_slot_as_separate_attributes()
    {
        var env = GpuInventoryEnvelopeFactory.BuildForRenderNode(Node, RenderPath, 993, "660", Igpu, Observed);

        env.Attributes.Should().ContainKey("driver").WhoseValue.Should().Be("i915");
        env.Attributes.Should().ContainKey("vendorId").WhoseValue.Should().Be("8086");
        env.Attributes.Should().ContainKey("deviceId").WhoseValue.Should().Be("46A6");
        env.Attributes.Should().ContainKey("pciSlot").WhoseValue.Should().Be("0000:00:02.0");
    }

    [Fact]
    public void Omits_every_identity_attribute_the_identity_left_null()
    {
        var identity = new RenderNodeIdentity("i915", null, null, null, "Onboard - Video");

        var env = GpuInventoryEnvelopeFactory.BuildForRenderNode(Node, RenderPath, 993, "660", identity, Observed);

        env.Attributes.Should().ContainKey("driver");
        env.Attributes.Should().NotContainKeys("vendorId", "deviceId", "pciSlot");
    }

    [Fact]
    public void Keeps_the_firmware_label_when_it_is_the_only_thing_known()
    {
        var identity = new RenderNodeIdentity(null, null, null, null, "Onboard - Video");

        var env = GpuInventoryEnvelopeFactory.BuildForRenderNode(Node, RenderPath, 993, "660", identity, Observed);

        env.Label.Should().Be("Onboard - Video");
    }
}
