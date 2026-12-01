using System.Net;
using System.Text;
using AwesomeAssertions;
using Reeve.Discovery.Contracts;
using Reeve.Discovery.Host.Providers;

namespace Reeve.Discovery.Host.Tests;

public sealed class SsdpResponseParsingTests
{
    private static readonly IPEndPoint Responder = new(IPAddress.Parse("192.168.1.20"), 49152);

    private static byte[] Response(params string[] headers) =>
        Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\n" + string.Concat(headers.Select(h => h + "\r\n")) + "\r\n");

    [Fact]
    public void A_well_formed_response_becomes_a_candidate_with_its_metadata()
    {
        var envelope = SsdpDiscoveryProvider.ParseSsdpResponse(
            Response(
                "USN: uuid:2fac1234-31f8-11b4-a222-08002b34c003::upnp:rootdevice",
                "ST: upnp:rootdevice",
                "SERVER: Linux/5.10 UPnP/1.0 Example/1.0",
                "LOCATION: http://192.168.1.20:49152/description.xml"),
            Responder);

        envelope.Should().NotBeNull();
        envelope!.Type.Should().Be("ssdp");
        envelope.Identifier.Should().Be("uuid:2fac1234-31f8-11b4-a222-08002b34c003::upnp:rootdevice");
        envelope.Metadata.Should().Contain(EnvelopeMetadataKeys.SsdpLocation, "http://192.168.1.20:49152/description.xml");
        envelope.Metadata.Should().Contain(EnvelopeMetadataKeys.SsdpSt, "upnp:rootdevice");
        envelope.Metadata.Should().Contain(EnvelopeMetadataKeys.SsdpServer, "Linux/5.10 UPnP/1.0 Example/1.0");
        envelope.Metadata.Should().Contain(EnvelopeMetadataKeys.SsdpAddress, "192.168.1.20");
    }

    [Theory]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("http://127.0.0.1:8080/description.xml")]
    [InlineData("http://192.168.1.21:49152/description.xml")]
    [InlineData("http://printer.local/description.xml")]
    [InlineData("file:///etc/passwd")]
    [InlineData("gopher://192.168.1.20:70/")]
    [InlineData("http://user:pass@192.168.1.20/description.xml")]
    [InlineData("/description.xml")]
    public void A_location_that_is_not_an_http_url_on_the_responder_is_dropped(string location)
    {
        var envelope = SsdpDiscoveryProvider.ParseSsdpResponse(
            Response("USN: uuid:device-1", $"LOCATION: {location}"), Responder);

        envelope.Should().NotBeNull();
        envelope!.Metadata.Should().NotContainKey(EnvelopeMetadataKeys.SsdpLocation);
    }

    [Fact]
    public void An_https_location_on_the_responder_is_kept()
    {
        SsdpDiscoveryProvider.ValidateLocation("https://192.168.1.20:8443/desc.xml", Responder.Address)
            .Should().Be("https://192.168.1.20:8443/desc.xml");
    }

    [Fact]
    public void An_ipv4_mapped_responder_matches_its_ipv4_location()
    {
        SsdpDiscoveryProvider.ValidateLocation(
                "http://192.168.1.20/desc.xml", IPAddress.Parse("192.168.1.20").MapToIPv6())
            .Should().Be("http://192.168.1.20/desc.xml");
    }

    [Fact]
    public void A_header_value_with_control_characters_is_dropped()
    {
        var envelope = SsdpDiscoveryProvider.ParseSsdpResponse(
            Response("USN: uuid:device-1", "SERVER: Example\rinfo: forged log line", "ST: upnp:\u001b[31mrootdevice"),
            Responder);

        envelope.Should().NotBeNull();
        envelope!.Metadata.Should().NotContainKey(EnvelopeMetadataKeys.SsdpServer);
        envelope.Metadata.Should().NotContainKey(EnvelopeMetadataKeys.SsdpSt);
    }

    [Fact]
    public void A_usn_with_control_characters_drops_the_response()
    {
        SsdpDiscoveryProvider.ParseSsdpResponse(Response("USN: uuid:device-1\u0000injected"), Responder)
            .Should().BeNull();
    }

    [Fact]
    public void An_overlong_header_value_is_dropped()
    {
        var envelope = SsdpDiscoveryProvider.ParseSsdpResponse(
            Response("USN: uuid:device-1", "SERVER: " + new string('a', SsdpDiscoveryProvider.MaxHeaderValueLength + 1)),
            Responder);

        envelope.Should().NotBeNull();
        envelope!.Metadata.Should().NotContainKey(EnvelopeMetadataKeys.SsdpServer);

        SsdpDiscoveryProvider.ParseSsdpResponse(
                Response("USN: uuid:" + new string('a', SsdpDiscoveryProvider.MaxHeaderValueLength)), Responder)
            .Should().BeNull();
    }

    [Fact]
    public void An_oversized_datagram_is_ignored()
    {
        var padding = new string('x', SsdpDiscoveryProvider.MaxDatagramBytes);
        SsdpDiscoveryProvider.ParseSsdpResponse(Response("USN: uuid:device-1", "X-PAD: " + padding), Responder)
            .Should().BeNull();
    }

    [Fact]
    public void Lines_after_the_end_of_the_headers_are_not_read_as_headers()
    {
        var datagram = Encoding.UTF8.GetBytes(
            "HTTP/1.1 200 OK\r\nST: upnp:rootdevice\r\n\r\nUSN: uuid:from-the-body\r\n");

        SsdpDiscoveryProvider.ParseSsdpResponse(datagram, Responder).Should().BeNull();
    }

    [Fact]
    public void A_response_that_is_not_an_ssdp_answer_is_ignored()
    {
        SsdpDiscoveryProvider.ParseSsdpResponse(
                Encoding.UTF8.GetBytes("HTTP/1.1 404 Not Found\r\nUSN: uuid:device-1\r\n\r\n"), Responder)
            .Should().BeNull();
    }

    [Theory]
    [InlineData("169.254.169.254", "http://169.254.169.254/latest/meta-data/")]
    [InlineData("168.63.129.16", "http://168.63.129.16/machine")]
    [InlineData("100.100.100.200", "http://100.100.100.200/latest/meta-data/")]
    [InlineData("fd00:ec2::254", "http://[fd00:ec2::254]/latest/meta-data/")]
    [InlineData("127.0.0.1", "http://127.0.0.1:10250/pods")]
    [InlineData("::1", "http://[::1]/")]
    [InlineData("0.0.0.0", "http://0.0.0.0:8080/")]
    [InlineData("255.255.255.255", "http://255.255.255.255/")]
    [InlineData("239.255.255.250", "http://239.255.255.250:1900/")]
    [InlineData("169.254.170.2", "http://169.254.170.2/v2/credentials/x")]
    [InlineData("169.254.170.23", "http://169.254.170.23/v1/credentials")]
    public void A_location_on_a_loopback_unspecified_broadcast_multicast_or_metadata_address_is_dropped_even_from_that_address(
        string responder, string location)
    {
        SsdpDiscoveryProvider.ValidateLocation(location, IPAddress.Parse(responder)).Should().BeNull();
    }

    [Fact]
    public void A_link_local_location_from_its_own_address_is_kept()
    {
        SsdpDiscoveryProvider.ValidateLocation("http://169.254.12.34:80/desc.xml", IPAddress.Parse("169.254.12.34"))
            .Should().Be("http://169.254.12.34/desc.xml");
    }

    [Theory]
    [InlineData("http://0xC0A80114/desc.xml")]
    [InlineData("http://3232235796/desc.xml")]
    [InlineData("http://0300.0250.01.024/desc.xml")]
    [InlineData("http://192.168.276/desc.xml")]
    public void A_location_with_an_unusual_spelling_of_the_responder_is_passed_on_in_canonical_form(string location)
    {
        SsdpDiscoveryProvider.ValidateLocation(location, Responder.Address).Should().Be("http://192.168.1.20/desc.xml");
    }

    [Fact]
    public void A_header_value_with_invisible_formatting_characters_is_dropped()
    {
        SsdpDiscoveryProvider.ParseSsdpResponse(Response("USN: uuid:\u202egnp.exe"), Responder).Should().BeNull();
        SsdpDiscoveryProvider.ParseSsdpResponse(Response("USN: uuid:dev\U000E0049\U000E0047"), Responder).Should().BeNull();

        var envelope = SsdpDiscoveryProvider.ParseSsdpResponse(
            Response("USN: uuid:device-1", "SERVER: a\u2028b", "ST: up\u200bnp:rootdevice"), Responder);
        envelope.Should().NotBeNull();
        envelope!.Metadata.Should().NotContainKey(EnvelopeMetadataKeys.SsdpServer);
        envelope.Metadata.Should().NotContainKey(EnvelopeMetadataKeys.SsdpSt);
    }

    private static DiscoveryCandidateEnvelope Candidate(string usn) =>
        new("ssdp", usn, new Dictionary<string, object?>(), DateTimeOffset.UtcNow);

    [Fact]
    public void The_collector_adds_new_candidates_up_to_its_capacity_and_ignores_repeats()
    {
        var collector = new SsdpCandidateCollector(capacity: 2, perAddressCapacity: 10);
        var source = Responder.Address;

        collector.TryAdd(Candidate("uuid:a"), source).Should().BeTrue();
        collector.TryAdd(Candidate("UUID:A"), source).Should().BeFalse();
        collector.TryAdd(Candidate("uuid:b"), IPAddress.Parse("192.168.1.21")).Should().BeTrue();
        collector.TryAdd(Candidate("uuid:c"), IPAddress.Parse("192.168.1.22")).Should().BeFalse();

        collector.Count.Should().Be(2);
        collector.Rejected.Should().Be(1);
    }

    [Fact]
    public void One_address_cannot_crowd_out_the_others()
    {
        var collector = new SsdpCandidateCollector(capacity: 10, perAddressCapacity: 2);
        var flooder = IPAddress.Parse("192.168.1.66");

        for (var i = 0; i < 100; i++)
        {
            collector.TryAdd(Candidate($"uuid:flood-{i}"), flooder);
        }

        collector.TryAdd(Candidate("uuid:real-device"), Responder.Address).Should().BeTrue();
        collector.Count.Should().Be(3);
        collector.Rejected.Should().Be(98);
    }

    [Fact]
    public void A_location_whose_canonical_form_is_over_the_length_limit_is_dropped()
    {
        var location = "http://192.168.1.20/" + new string('%', 170);
        location.Length.Should().BeLessThan(SsdpDiscoveryProvider.MaxHeaderValueLength);
        SsdpDiscoveryProvider.ValidateLocation(location, Responder.Address).Should().BeNull();
    }
}
