using System.Text.Json.Serialization;
using Woodpile.Git.Model;

namespace Woodpile.Git.Ops;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(RewritePlan))]
internal partial class RewritePlanJsonContext : JsonSerializerContext
{
}
