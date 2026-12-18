namespace Woodpile.Core.Model;

public sealed record RewriteEligibility(
    bool CanRewrite,
    string? Reason,
    bool IsRoot);
