using System.Text.Json.Serialization;

namespace Woodpile.Git.Model;

[JsonConverter(typeof(RewritePlanJsonConverter))]
public sealed record RewritePlan(string Sha, RewriteAction Action);
