using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Platform.Text;

namespace Woodpile.App.ViewModels.Flows;

/// <summary>Update submodules from the sidebar and the Changes view.</summary>
// No ConfigureAwait(false) here: the dialogs and the bound properties need the UI thread.
public sealed class SubmoduleFlow(OperationRunner operations)
{
    /// <summary>Asks only when the update leaves a commit that no branch or tag has.</summary>
    public Task UpdateAsync(RepoTabViewModel tab)
    {
        var submoduleOps = new SubmoduleOps(tab.Session.Runner);
        return operations.RunAfterCheckAsync(
            tab,
            ProgressTitle.For("Updating submodules"),
            async token => CreateQuestion(await submoduleOps.ReadLostHeadsAsync(tab.RepoPath, token)),
            "Nothing was updated. A submodule moved to another commit that no branch or tag has. Update again to see it.",
            (output, token) => submoduleOps.UpdateCheckedAsync(tab.RepoPath, output, token));
    }

    private static ConfirmRequest? CreateQuestion(IReadOnlyList<SubmoduleHead> lost) => lost.Count == 0 ? null : new(
        "Update submodules",
        "Update submodules?",
        lost.Count == 1
            ? "1 submodule is on a commit that no branch or tag has. The update checks out another commit, and this one can be lost. To keep it, cancel, open the submodule and create a branch."
            : $"{lost.Count} submodules are on commits that no branch or tag has. The update checks out other commits, and these can be lost. To keep them, cancel, open the submodules in the list and create a branch in each one. Then update again to see if any are left.",
        "Update submodules",
        Dangerous: true,
        [.. lost.Select(submodule => $"{submodule.Path} ({ShaText.ShortSha(submodule.Sha)})")]);
}
