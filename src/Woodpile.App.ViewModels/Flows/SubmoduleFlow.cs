using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels.Flows;

/// <summary>Update submodules from the sidebar and the Changes view.</summary>
// No ConfigureAwait(false) here: the dialogs and the bound properties need the UI thread.
public sealed class SubmoduleFlow(MainWindowViewModel main, OperationRunner operations, IDialogs dialogs)
{
    /// <summary>Asks only when the update leaves a commit that no branch or tag has.</summary>
    public async Task UpdateAsync(RepoTabViewModel tab)
    {
        var submoduleOps = new SubmoduleOps(tab.Session.Runner);
        var lost = await submoduleOps.ReadLostHeadsAsync(tab.RepoPath);
        if (lost.Count > 0)
        {
            main.BeginDialog(tab);
            if (!await dialogs.ConfirmAsync(CreateRequest(lost)))
            {
                return;
            }
        }

        await operations.RunAsync(tab, "Updating submodules", (output, token) => tab.ExecuteAndRefreshAsync(
            async queuedToken =>
            {
                if ((await submoduleOps.ReadLostHeadsAsync(tab.RepoPath, queuedToken)).Except(lost).Any())
                {
                    throw new InvalidOperationException(
                        "Nothing was updated. A submodule moved to another commit that no branch or tag has. Update again to see it.");
                }

                await submoduleOps.UpdateAsync(tab.RepoPath, output, queuedToken);
            },
            token));
    }

    private static ConfirmRequest CreateRequest(IReadOnlyList<SubmoduleInfo> lost) => new(
        "Update submodules",
        "Update submodules?",
        lost.Count == 1
            ? "1 submodule is on a commit that no branch or tag has. The update checks out another commit, and this one can be lost. To keep it, cancel, open the submodule and create a branch."
            : $"{lost.Count} submodules are on commits that no branch or tag has. The update checks out other commits, and these can be lost. To keep them, cancel, open each submodule and create a branch.",
        "Update submodules",
        Dangerous: true,
        [.. lost.Select(submodule => $"{submodule.Sha[..7]} {submodule.Path}")]);
}
