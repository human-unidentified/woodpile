using System.Text;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Ops;
using Woodpile.Platform.Text;

namespace Woodpile.App.ViewModels;

/// <summary>The question and the report of "Update all branches".</summary>
public static class UpdateAllText
{
    /// <returns>Null when every move is a fast-forward.</returns>
    public static ConfirmRequest? CreateQuestion(string repoPath, IReadOnlyList<BranchUpdateStep> plan)
    {
        // The dialog shows only the first items, and the current branch also changes files.
        var moves = plan.Where(step => step.NeedsConfirmation).OrderByDescending(step => step.IsCurrent).ToList();
        if (moves.Count == 0)
        {
            return null;
        }

        var one = moves.Count == 1;
        var current = moves[0].IsCurrent
            ? $"Woodpile runs git reset --hard on the current branch {moves[0].Branch} in {repoPath}. "
            : string.Empty;
        return new ConfirmRequest(
            "Update all branches",
            one ? "Reset 1 branch to its rebased upstream?" : $"Reset {moves.Count} branches to their rebased upstreams?",
            $"{current}The upstream has a copy of every commit of {(one ? "this branch" : "these branches")}, but the files can differ. "
                + $"A backup ref keeps the old commit{(one ? "" : " of each branch")}. Cancel updates no branch.",
            "Reset and update",
            Dangerous: true,
            [.. moves.Select(step =>
                $"{step.Branch}{(step.IsCurrent ? " (current)" : "")}: {ShaText.ShortSha(step.OldSha)} to {ShaText.ShortSha(step.NewSha)}")]);
    }

    /// <summary>One line for each branch that moved or was skipped, then the summary.</summary>
    public static string Report(IReadOnlyList<BranchUpdateResult> results)
    {
        var lines = results
            .Select(result => (result.Step.Branch, Text: Describe(result)))
            .Where(line => line.Text is not null)
            .ToList();
        var width = lines.Select(line => line.Branch.Length).DefaultIfEmpty().Max();
        var report = new StringBuilder();
        foreach (var (branch, text) in lines)
        {
            report.Append(branch.PadRight(width)).Append("  ").Append(text).Append('\n');
        }

        report.Append(Summary(results)).Append('\n');
        if (results.Any(result => result.Outcome == BranchUpdateOutcome.Rebased))
        {
            report.Append("To undo a reset, open Actions > Backups…\n");
        }

        return report.ToString();
    }

    public static string Summary(IReadOnlyList<BranchUpdateResult> results)
    {
        int Count(BranchUpdateOutcome outcome) => results.Count(result => result.Outcome == outcome);
        int Unchanged(BranchUpdateKind kind) => results.Count(result => result.Outcome == BranchUpdateOutcome.Unchanged && result.Step.Kind == kind);

        var ahead = Unchanged(BranchUpdateKind.Ahead);
        var noUpstream = Unchanged(BranchUpdateKind.NoUpstream);
        return $"{Count(BranchUpdateOutcome.Updated)} updated, {Count(BranchUpdateOutcome.Rebased)} rebased, "
            + $"{Unchanged(BranchUpdateKind.UpToDate)} up to date, {Count(BranchUpdateOutcome.Skipped)} skipped, {Count(BranchUpdateOutcome.Failed)} failed"
            + (ahead > 0 ? $", {ahead} ahead" : "")
            + (noUpstream > 0 ? $", {noUpstream} with no upstream" : "");
    }

    private static string? Describe(BranchUpdateResult result)
    {
        var step = result.Step;
        var text = result.Outcome switch
        {
            BranchUpdateOutcome.Updated => $"updated, fast-forward to {step.Upstream}",
            BranchUpdateOutcome.Rebased => $"upstream was rebased, reset to {step.Upstream}",
            BranchUpdateOutcome.Failed => $"failed, {result.Reason}",
            BranchUpdateOutcome.Skipped when step.Kind == BranchUpdateKind.Diverged =>
                $"diverged, {step.OwnCommits} own {(step.OwnCommits == 1 ? "commit" : "commits")}, update it manually",
            BranchUpdateOutcome.Skipped => $"skipped, {result.Reason}",
            _ => null,
        };
        return result.SubmoduleProblem is { } problem ? $"{text}. Some submodules were not updated: {problem}" : text;
    }
}
