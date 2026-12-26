using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels;

/// <summary>Says if the history must load again after an own command. Otherwise only its labels change.</summary>
public static class HistoryAfterCommand
{
    /// <param name="failedParts">The parts of the tab that git could not read. The current tips are old then.</param>
    public static bool NeedsLoad(HistoryTips? loaded, HistoryTips? current, RepoChangeKind failedParts) =>
        (failedParts & (RepoChangeKind.Status | RepoChangeKind.Refs)) != 0 || HistoryTips.NeedsReload(loaded, current);
}
