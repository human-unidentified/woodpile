using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels.Flows;

/// <summary>Pull from the toolbar and the menus.</summary>
// No ConfigureAwait(false) here: the dialogs and the bound properties need the UI thread.
public sealed class PullFlow(MainWindowViewModel main, OperationRunner operations, IDialogs dialogs)
{
    /// <param name="selectedRemoteBranch">The remote branch that the user chose in a menu, with the remote name.</param>
    public async Task RunAsync(RepoTabViewModel tab, string? selectedRemoteBranch = null)
    {
        var remotes = await tab.GetRemotesAsync();
        if (remotes.Count == 0)
        {
            await ShowErrorAsync(tab, "No remote repository configured.");
            return;
        }

        await tab.RefreshStatusAsync();
        var selected = selectedRemoteBranch is null
            ? null
            : RemoteBranchName.Split(remotes.Select(remote => remote.Name), selectedRemoteBranch);
        if (selectedRemoteBranch is not null && selected is null)
        {
            await ShowErrorAsync(tab, "The selected branch has no configured remote.");
            return;
        }

        var defaultRemote = selected?.Remote
            ?? await tab.ResolveRemoteAsync(main.PullRemote)
            ?? remotes[0].Name;
        var selectedBranch = selected?.Branch;
        var branches = await ReadBranchesAsync(defaultRemote);

        var configured = await new RemoteOps(tab.Session.Runner).ReadConfiguredPullStrategyAsync(tab.RepoPath);

        var request = new PullDialogRequest(
            remotes,
            branches,
            tab.BranchName,
            tab.Upstream,
            defaultRemote,
            selectedBranch,
            main.PullCommitMerged,
            main.PullIncludeMessages,
            main.PullNoFastForward,
            PullMode.For(PullBehaviorText.Parse(main.GetRepositorySettings(tab.RepoPath).PullBehavior), main.PullRebase, configured),
            ReadBranchesAsync,
            remote => tab.ListRemoteHeadsAsync(remote),
            Behind: selectedRemoteBranch is null && tab.HasBehind ? tab.Behind : null);
        main.BeginDialog(tab);
        var result = await dialogs.ShowPullAsync(request);
        if (result is null)
        {
            return;
        }

        var options = new PullOptions(
            result.Remote,
            result.RemoteBranch,
            result.CommitMerged,
            result.IncludeMessages,
            result.NoFastForward,
            result.Rebase,
            result.FastForwardOnly);

        var detail = $"{result.Remote}/{result.RemoteBranch} into {tab.BranchName}";
        if (await PullAsync(tab, ProgressTitle.Pull, options, detail))
        {
            main.PullRemote = result.Remote;
            main.PullCommitMerged = result.CommitMerged;
            main.PullIncludeMessages = result.IncludeMessages;
            main.PullNoFastForward = result.NoFastForward;
            // A rebase from the git settings of one repository must not preselect a rebase in the others.
            if (!(result.Rebase && configured == PullStrategy.Rebase))
            {
                main.PullRebase = result.Rebase;
            }

            main.PersistPreferences();
        }

        async Task<IReadOnlyList<string>> ReadBranchesAsync(string remote)
        {
            var names = (await tab.GetCachedRemoteBranchNamesAsync(remote)).ToList();
            if (selectedBranch is not null && remote == defaultRemote && !names.Contains(selectedBranch, StringComparer.Ordinal))
            {
                names.Add(selectedBranch);
            }

            return names;
        }
    }

    /// <summary>Pulls the current branch from its upstream with no dialog.</summary>
    public async Task RunUpstreamAsync(RepoTabViewModel tab)
    {
        // A pull without the dialog does not show its mode, so a last choice from another repository must not start a rebase.
        var configured = await new RemoteOps(tab.Session.Runner).ReadConfiguredPullStrategyAsync(tab.RepoPath);
        var strategy = PullMode.For(
            PullBehaviorText.Parse(main.GetRepositorySettings(tab.RepoPath).PullBehavior), lastWasRebase: false, configured);
        await PullAsync(tab, ProgressTitle.For("Pull"), new PullOptions(
            Rebase: strategy == PullStrategy.Rebase,
            FastForwardOnly: strategy == PullStrategy.FastForwardOnly));
    }

    private static ConfirmRequest RewriteQuestion(UpstreamRewriteInfo rewrite)
    {
        var one = rewrite.Equivalent == 1;
        var detail = $"Commits only on your branch: {rewrite.Ahead}. Only on the upstream: {rewrite.Behind}.\n\n"
            + "Rebase your commits onto the upstream? Woodpile creates a backup ref first.";
        var removed = rewrite.Removed.Count;
        if (removed > 0)
        {
            detail += removed == 1
                ? "\n\nThe rebase removes the commit below. The upstream does not have its patch. Actions > Backups keeps it."
                : $"\n\nThe rebase removes the {removed} commits below. The upstream does not have their patches. Actions > Backups keeps them.";
        }

        return new ConfirmRequest(
            "Upstream rewritten",
            $"{rewrite.Upstream} appears to have been rewritten. It has {rewrite.Equivalent} of your local "
                + $"{(one ? "commits as another commit" : "commits as other commits")}.",
            detail,
            "Rebase",
            Dangerous: true,
            Items(rewrite.Removed));
    }

    private static ConfirmRequest LossQuestion(RebaseLoss loss)
    {
        var count = loss.Commits.Count;
        var detail = count == 1
            ? "Pull with rebase removes the commit below. Woodpile creates a backup ref first. Actions > Backups keeps it."
            : $"Pull with rebase removes the {count} commits below. Woodpile creates a backup ref first. Actions > Backups keeps them.";
        if (loss.Commits.Any(commit => commit.Parents.Count > 1))
        {
            detail += "\n\nA rebase does not make again the changes that only a merge commit has.";
        }

        return new ConfirmRequest(
            "Rebase removes commits",
            $"{loss.Upstream} does not have the changes of {(count == 1 ? "1 commit" : $"{count} commits")} of your branch.",
            detail,
            "Rebase",
            Dangerous: true,
            Items(loss.Commits));
    }

    // The pull after a question turns "rebase.updateRefs" off.
    private static ConfirmRequest WithUpdateRefsNote(ConfirmRequest question, bool updateRefs) => updateRefs
        ? question with { Detail = question.Detail + "\n\nOther branches are not moved, although rebase.updateRefs is on." }
        : question;

    private static List<string> Shas(IEnumerable<Commit> commits) => commits.Select(commit => commit.Sha).ToList();

    private static List<string> Items(IEnumerable<Commit> commits) =>
        commits.Select(commit => $"{commit.ShortSha} {commit.Subject}").ToList();

    private Task ShowErrorAsync(RepoTabViewModel tab, string message)
    {
        main.BeginDialog(tab);
        return dialogs.ShowErrorAsync("Pull", message);
    }

    /// <summary>Pulls. When the pull stops after its fetch with a question, asks it and pulls again.</summary>
    /// <returns>False when the pull stopped at a question.</returns>
    private async Task<bool> PullAsync(RepoTabViewModel tab, ProgressTitle title, PullOptions options, string? detail = null)
    {
        while (true)
        {
            ConfirmRequest? question = null;
            var confirmed = options;
            await operations.RunAsync(
                tab,
                title,
                async (output, token) =>
                {
                    try
                    {
                        var kind = options.Rebase ? ProgressKind.Rewrite : ProgressKind.Local;
                        return await tab.PullAsync(options, output, () => tab.Progress.ChangeKind(kind), token);
                    }
                    catch (UpstreamRewrittenException exception)
                    {
                        question = WithUpdateRefsNote(RewriteQuestion(exception.Rewrite), exception.UpdateRefs);
                        confirmed = options with
                        {
                            Rebase = true,
                            FastForwardOnly = false,
                            ExpectedUpstream = exception.Rewrite.UpstreamSha,
                            ConfirmedLosses = Shas(exception.Rewrite.Removed),
                        };
                    }
                    catch (RebaseLossException exception)
                    {
                        question = WithUpdateRefsNote(LossQuestion(exception.Loss), exception.Loss.UpdateRefs);
                        confirmed = options with
                        {
                            ExpectedUpstream = exception.Loss.UpstreamSha,
                            ConfirmedLosses = Shas(exception.Loss.Commits),
                        };
                    }

                    return null;
                },
                detail,
                kind: ProgressKind.Network);
            if (question is null)
            {
                return true;
            }

            if (tab.Progress.StopRequested)
            {
                return false;
            }

            tab.Progress.Dismiss();
            if (!ReferenceEquals(main.ActiveTab, tab))
            {
                main.StatusMessage = $"The pull of {tab.Title} stopped with the question \"{question.Title}\". Pull again to see it.";
                return false;
            }

            main.BeginDialog(tab);
            if (!await dialogs.ConfirmAsync(question))
            {
                return false;
            }

            options = confirmed;
        }
    }
}
