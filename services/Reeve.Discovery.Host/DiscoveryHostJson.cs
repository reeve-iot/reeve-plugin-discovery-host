using System.Text.Json;
using System.Text.Json.Serialization;
using Reeve.Discovery.Contracts;

namespace Reeve.Discovery.Host;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(DiscoveryCandidateEnvelope[]))]
[JsonSerializable(typeof(HardwareInventoryEnvelope[]))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(int))]
internal sealed partial class DiscoveryHostJson : JsonSerializerContext;
