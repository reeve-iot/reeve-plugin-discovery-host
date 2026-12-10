using System.Net;
using System.Text.Json;
using AwesomeAssertions;
using Reeve.Discovery.Contracts;
using Reeve.Discovery.Host.Providers;

namespace Reeve.Discovery.Host.Tests;

public sealed class BackendDiscoveryReporterTests
{
    private const string BaseAddress = "http://backend.test/";
    private const string Token = "test-workload-token";

    private static (BackendDiscoveryReporter Reporter, StubHandler Handler, CapturingLogger<BackendDiscoveryReporter> Logger) CreateReporter(
        HttpStatusCode status = HttpStatusCode.Accepted)
    {
        var handler = new StubHandler(status);
        var http = new HttpClient(handler)
        {
            BaseAddress = new Uri(BaseAddress),
        };
        http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", Token);

        var logger = new CapturingLogger<BackendDiscoveryReporter>();
        return (new BackendDiscoveryReporter(http, logger), handler, logger);
    }

    private static DiscoveryCandidateEnvelope SampleCandidate() => new(
        Type: "ssdp",
        Identifier: "uuid:device-A::upnp:rootdevice",
        Metadata: new Dictionary<string, object?> { ["address"] = "192.0.2.10" },
        ObservedAtUtc: new DateTimeOffset(2026, 7, 17, 10, 0, 0, TimeSpan.Zero));

    private static HardwareInventoryEnvelope SampleInventory(string nodeName = "worker-1", string devicePath = "/dev/serial/by-id/usb-x") => new(
        NodeName: nodeName,
        DeviceKind: "usb-serial",
        DevicePath: devicePath,
        Label: "Silicon Labs CP2102",
        Attributes: new Dictionary<string, object?> { ["vendor"] = "10c4" },
        ObservedAtUtc: new DateTimeOffset(2026, 7, 17, 10, 0, 0, TimeSpan.Zero));


    [Fact]
    public async Task EnsureStartedAsync_completes_when_the_backend_url_and_the_token_are_set()
    {
        var (reporter, _, logger) = CreateReporter();
        var previousUrl = Environment.GetEnvironmentVariable(BackendDiscoveryReporter.BackendUrlEnvVar);
        var previousToken = Environment.GetEnvironmentVariable(BackendDiscoveryReporter.WorkloadTokenEnvVar);
        Environment.SetEnvironmentVariable(BackendDiscoveryReporter.BackendUrlEnvVar, BaseAddress);
        Environment.SetEnvironmentVariable(BackendDiscoveryReporter.WorkloadTokenEnvVar, Token);
        try
        {
            await reporter.EnsureStartedAsync(CancellationToken.None);

            logger.Messages.Should().Contain($"discovery.host.backend: reporting to {BaseAddress}");
        }
        finally
        {
            Environment.SetEnvironmentVariable(BackendDiscoveryReporter.BackendUrlEnvVar, previousUrl);
            Environment.SetEnvironmentVariable(BackendDiscoveryReporter.WorkloadTokenEnvVar, previousToken);
        }
    }

    [Fact]
    public async Task PublishAsync_posts_single_element_array_with_bearer_header()
    {
        var (reporter, handler, _) = CreateReporter();

        await reporter.PublishAsync(SampleCandidate(), CancellationToken.None);

        handler.Requests.Should().HaveCount(1);
        var request = handler.Requests[0];

        request.Method.Should().Be(HttpMethod.Post);
        request.RequestUri!.AbsolutePath.Should().Be("/api/workloads/self/discovery-candidates");

        request.Headers.Authorization.Should().NotBeNull();
        request.Headers.Authorization!.Scheme.Should().Be("Bearer");
        request.Headers.Authorization.Parameter.Should().Be(Token);

        using var doc = JsonDocument.Parse(handler.Bodies[0]);
        doc.RootElement.ValueKind.Should().Be(JsonValueKind.Array);
        doc.RootElement.GetArrayLength().Should().Be(1);
        doc.RootElement[0].GetProperty("type").GetString().Should().Be("ssdp");
        doc.RootElement[0].GetProperty("identifier").GetString().Should().Be("uuid:device-A::upnp:rootdevice");
    }

    [Fact]
    public async Task PublishAsync_serializes_every_metadata_value_kind_the_providers_emit()
    {
        var (reporter, handler, _) = CreateReporter();
        var candidate = SampleCandidate() with
        {
            Metadata = new Dictionary<string, object?>
            {
                ["address"] = "192.0.2.10",
                ["port"] = 1900,
            },
        };

        await reporter.PublishAsync(candidate, CancellationToken.None);

        handler.Requests.Should().HaveCount(1);
        using var doc = JsonDocument.Parse(handler.Bodies[0]);
        var metadata = doc.RootElement[0].GetProperty("metadata");
        metadata.GetProperty("address").GetString().Should().Be("192.0.2.10");
        metadata.GetProperty("port").GetInt32().Should().Be(1900);
    }

    [Fact]
    public async Task PublishInventoryAsync_serializes_integer_attributes()
    {
        var (reporter, handler, _) = CreateReporter();
        var inventory = SampleInventory() with
        {
            Attributes = new Dictionary<string, object?>
            {
                [GpuInventoryEnvelopeFactory.GroupIdAttribute] = 44,
                [GpuInventoryEnvelopeFactory.ModeAttribute] = "0660",
            },
        };

        await reporter.PublishInventoryAsync(inventory, CancellationToken.None);

        handler.Requests.Should().HaveCount(1);
        using var doc = JsonDocument.Parse(handler.Bodies[0]);
        var attributes = doc.RootElement[0].GetProperty("attributes");
        attributes.GetProperty("gid").GetInt32().Should().Be(44);
        attributes.GetProperty("mode").GetString().Should().Be("0660");
    }

    [Fact]
    public async Task PublishInventoryAsync_posts_single_element_array_to_inventory_endpoint()
    {
        var (reporter, handler, _) = CreateReporter();

        await reporter.PublishInventoryAsync(SampleInventory(), CancellationToken.None);

        handler.Requests.Should().HaveCount(1);
        handler.Requests[0].RequestUri!.AbsolutePath.Should().Be("/api/workloads/self/hardware-inventory");

        using var doc = JsonDocument.Parse(handler.Bodies[0]);
        doc.RootElement.ValueKind.Should().Be(JsonValueKind.Array);
        doc.RootElement.GetArrayLength().Should().Be(1);
        doc.RootElement[0].GetProperty("nodeName").GetString().Should().Be("worker-1");
    }

    [Theory]
    [InlineData("", "/dev/serial/by-id/usb-x")]
    [InlineData("   ", "/dev/serial/by-id/usb-x")]
    [InlineData("worker-1", "")]
    [InlineData("worker-1", "   ")]
    public async Task PublishInventoryAsync_drops_when_node_or_path_blank(string node, string path)
    {
        var (reporter, handler, _) = CreateReporter();

        await reporter.PublishInventoryAsync(SampleInventory(node, path), CancellationToken.None);

        handler.Requests.Should().BeEmpty("a record with no node identity or device path must be dropped, not POSTed");
    }


    [Fact]
    public async Task PublishAsync_non_success_is_swallowed_and_logged_as_a_warning()
    {
        var (reporter, handler, logger) = CreateReporter(HttpStatusCode.InternalServerError);

        await reporter.PublishAsync(SampleCandidate(), CancellationToken.None);

        handler.Requests.Should().HaveCount(1, "the reporter still attempts the POST");
        logger.Messages.Should().ContainSingle().Which.Should().Contain("500");
    }

    [Fact]
    public async Task PublishAsync_missing_type_is_dropped_with_a_warning_without_posting()
    {
        var (reporter, handler, logger) = CreateReporter();

        await reporter.PublishAsync(SampleCandidate() with { Type = "" }, CancellationToken.None);

        handler.Requests.Should().BeEmpty();
        logger.Messages.Should().ContainSingle();
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;

        public StubHandler(HttpStatusCode status) => _status = status;

        public List<HttpRequestMessage> Requests { get; } = [];
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(_status);
        }
    }
}
