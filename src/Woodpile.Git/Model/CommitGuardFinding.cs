namespace Woodpile.Git.Model;

/// <summary>One item of the check before a commit.</summary>
/// <param name="Preview">A masked secret or a file size. It never holds a whole secret.</param>
/// <param name="Fingerprint">A hash of the rule, the path and the content, for "do not warn again".</param>
public sealed record CommitGuardFinding(
    string RuleId,
    string Title,
    string Path,
    int? Line,
    string Preview,
    string Fingerprint);
