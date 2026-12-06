using System.Net.Http.Headers;
using Reeve.Discovery.Host;
using Reeve.Discovery.Host.Providers;

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = args, ContentRootPath = AppContext.BaseDirectory });

builder.Services.Configure<DiscoveryHostOptions>(
    builder.Configuration.GetSection("Discovery:Host"));

builder.Services.PostConfigure<DiscoveryHostOptions>(o =>
{
    if (string.IsNullOrWhiteSpace(o.NodeName))
    {
        o.NodeName = Environment.GetEnvironmentVariable("NODE_NAME");
    }
});

builder.Services.AddHttpClient<IDiscoveryReporter, BackendDiscoveryReporter>((_, client) =>
{
    var backendUrl = Environment.GetEnvironmentVariable(BackendDiscoveryReporter.BackendUrlEnvVar)
        ?? throw new InvalidOperationException(
            $"{BackendDiscoveryReporter.BackendUrlEnvVar} environment variable is required but was not set.");

    var token = Environment.GetEnvironmentVariable(BackendDiscoveryReporter.WorkloadTokenEnvVar)
        ?? throw new InvalidOperationException(
            $"{BackendDiscoveryReporter.WorkloadTokenEnvVar} environment variable is required but was not set.");

    client.BaseAddress = new Uri(backendUrl.EndsWith('/') ? backendUrl : backendUrl + "/");
    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
});

builder.Services.AddSingleton<SsdpDiscoveryProvider>();
builder.Services.AddSingleton<UsbDiscoveryProvider>();
builder.Services.AddSingleton<GpuDiscoveryProvider>();

builder.Services.AddHostedService<DiscoveryWorker>();

await builder.Build().RunAsync();
