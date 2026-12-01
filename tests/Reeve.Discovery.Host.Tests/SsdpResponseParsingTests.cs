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
        SsdpDiscoveryProvider.ValidateLocation("https://192.168.1.20:443/desc.xml", Responder.Address)
            .Should().Be("https://192.168.1.20:443/desc.xml");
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

    [Fact]
    public void Collecting_stops_at_capacity_but_still_accepts_repeats_of_known_candidates()
    {
        var results = new Dictionary<string, DiscoveryCandidateEnvelope>(StringComparer.OrdinalIgnoreCase);
        DiscoveryCandidateEnvelope Candidate(string usn) => new("ssdp", usn, new Dictionary<string, object?>(), DateTimeOffset.UtcNow);

        SsdpDiscoveryProvider.TryCollect(results, Candidate("uuid:a"), capacity: 2).Should().BeTrue();
        SsdpDiscoveryProvider.TryCollect(results, Candidate("uuid:b"), capacity: 2).Should().BeTrue();
        SsdpDiscoveryProvider.TryCollect(results, Candidate("UUID:A"), capacity: 2).Should().BeTrue();
        SsdpDiscoveryProvider.TryCollect(results, Candidate("uuid:c"), capacity: 2).Should().BeFalse();

        results.Keys.Should().BeEquivalentTo("uuid:a", "uuid:b");
    }
}
