namespace Woodpile.Git.Model;

public sealed record RewriteEligibility(
    bool CanRewrite,
    string? Reason,
    bool IsRoot);
