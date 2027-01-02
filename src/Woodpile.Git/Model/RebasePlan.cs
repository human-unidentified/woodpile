namespace Woodpile.Git.Model;

/// <param name="BaseSha">The parent of the oldest commit, or null when the plan starts at the root commit.</param>
/// <param name="Steps">All commits after the base, in the order in which git applies them.</param>
public sealed record RebasePlan(string? BaseSha, IReadOnlyList<RebaseStep> Steps);
