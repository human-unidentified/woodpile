using System.Text.Json.Serialization;
using Woodpile.Core.Model;

namespace Woodpile.Core.Ops;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(RewritePlan))]
internal partial class RewritePlanJsonContext : JsonSerializerContext
{
}
