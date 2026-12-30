using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

public static class OperationBannerFormatter
{
    public static OperationTitle Title(RepoState state, OperationInfo? info, string? currentBranch)
    {
        var source = info?.Source ?? string.Empty;
        return state switch
        {
            RepoState.Merging => string.IsNullOrEmpty(source)
                ? new OperationTitle("Merging", string.Empty, string.Empty, string.Empty)
                : new OperationTitle("Merging", source, "into", currentBranch ?? "HEAD"),
            RepoState.Rebasing => new OperationTitle(
                "Rebasing",
                string.IsNullOrEmpty(source) ? "detached HEAD" : source,
                string.IsNullOrEmpty(info?.Target) ? string.Empty : "onto",
                info?.Target ?? string.Empty),
            RepoState.ApplyingPatches => new OperationTitle("Applying", "patches", "to", currentBranch ?? "HEAD"),
            RepoState.CherryPicking => new OperationTitle("Cherry-picking", source, string.Empty, string.Empty),
            RepoState.Reverting => new OperationTitle("Reverting", source, string.Empty, string.Empty),
            RepoState.Bisecting => new OperationTitle("Bisecting", string.Empty, string.Empty, string.Empty),
            _ => new OperationTitle("Conflicts", string.Empty, string.Empty, string.Empty),
        };
    }

    /// <summary>False when git has no "--continue" for the state: a bisect, or conflicts of a stash or a squash merge.</summary>
    public static bool CanFinish(RepoState state) => state is not (RepoState.Clean or RepoState.Bisecting);

    public static string CountText(RepoState state, OperationInfo? info, int remaining, int total)
    {
        if (state == RepoState.Bisecting && total == 0 && remaining == 0)
        {
            return "To finish, run git bisect reset in a terminal";
        }

        var conflicts = total == 0 && remaining == 0
            ? "No conflicts"
            : remaining == 0
            ? "All conflicts resolved"
            : remaining == total || total < remaining
                ? $"{remaining} {Plural(remaining)} left"
                : $"{remaining} of {total} {Plural(total)} left";
        return state is RepoState.Rebasing or RepoState.ApplyingPatches && info is { Step: > 0, TotalSteps: > 0 }
            ? $"step {info.Step} of {info.TotalSteps} \u00B7 {conflicts}"
            : conflicts;
    }

    public static string SessionKey(RepoState state, OperationInfo? info) => $"{state}:{info?.Source}:{info?.Step}";

    public static string ContinueTooltip(string operationName, int remaining) =>
        remaining > 0
            ? $"Resolve {remaining} {Plural(remaining)} first"
            : $"Finish the {operationName} (git {operationName} --continue)";

    public static string AbortLoss(RepoState state) => state switch
    {
        RepoState.Rebasing => "Resolved conflicts and all uncommitted changes in tracked files are lost.",
        RepoState.ApplyingPatches => "The patches that are already applied are removed from the branch. All edits in the conflicted files and all staged changes are lost. If you committed since git am stopped, Git only ends the am and changes nothing.",
        _ => "All edits in the conflicted files and all staged changes are lost.",
    };

    public static string SkipLoss(RepoState state) => state == RepoState.Rebasing
        ? "Resolved conflicts and all uncommitted changes in tracked files are lost."
        : "All edits in the conflicted files and all staged changes are lost.";

    public static ConflictSideLabels SideLabels(RepoState state, OperationInfo? info, string? currentBranch)
    {
        var current = currentBranch ?? string.Empty;
        return state switch
        {
            RepoState.Rebasing => new ConflictSideLabels(
                string.IsNullOrEmpty(info?.Target) ? string.Empty : $"{info.Target} (upstream)",
                string.IsNullOrEmpty(info?.Source) ? string.Empty : $"{info.Source} commit"),
            RepoState.ApplyingPatches => new ConflictSideLabels(current, "patch"),
            RepoState.Merging or RepoState.CherryPicking or RepoState.Reverting => new ConflictSideLabels(current, info?.Source ?? string.Empty),
            _ => new ConflictSideLabels(current, string.Empty),
        };
    }

    private static string Plural(int count) => count == 1 ? "conflict" : "conflicts";
}
