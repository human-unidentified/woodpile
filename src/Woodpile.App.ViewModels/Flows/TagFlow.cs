using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Platform.Text;

namespace Woodpile.App.ViewModels.Flows;

/// <summary>Create, push, check out and delete tags.</summary>
// No ConfigureAwait(false) here: the dialogs and the bound properties need the UI thread.
public sealed class TagFlow(MainWindowViewModel main, OperationRunner operations, IDialogs dialogs)
{
    public async Task CreateAsync(RepoTabViewModel tab, bool useSelectedCommit)
    {
        if (useSelectedCommit && tab.CommitDetails.SelectedCommit is { } selected)
        {
            await CreateAsync(tab, selected.Sha, selected.ShortSha, selected.Subject);
            return;
        }

        try
        {
            var head = await tab.Session.ReadHeadAsync();
            if (string.IsNullOrEmpty(head.Sha))
            {
                main.BeginDialog(tab);
                await dialogs.ShowErrorAsync("New tag", "Repository has no commits.");
                return;
            }

            var body = await tab.Session.ReadBodyAsync(head.Sha);
            var subject = body.Split('\n')[0].TrimEnd('\r');
            var shortSha = ShaText.ShortSha(head.Sha);
            await CreateAsync(tab, head.Sha, shortSha, subject);
        }
        catch (GitException exception)
        {
            main.BeginDialog(tab);
            await dialogs.ShowErrorAsync("New tag", UiErrors.Format(exception));
        }
    }

    public async Task CreateAsync(RepoTabViewModel tab, string sha, string shortSha, string subject)
    {
        var remote = await tab.ResolveRemoteAsync(main.PushRemote);
        var existingTags = await tab.GetTagNamesAsync();
        var tagOps = new TagOps(tab.Session.Runner);
        main.BeginDialog(tab);
        var result = await dialogs.ShowNewTagAsync(new NewTagDialogRequest(
            shortSha,
            subject,
            remote,
            existingTags,
            (name, token) => tagOps.IsValidNameAsync(tab.RepoPath, name, token)));
        if (result is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(result.Name))
        {
            main.BeginDialog(tab);
            await dialogs.ShowErrorAsync("New tag", "Tag name is required.");
            return;
        }

        await operations.RunAsync(tab, ProgressTitle.For("Create tag"), (output, token) => tab.CreateTagAsync(
            result.Name,
            sha,
            result.Message,
            remote ?? string.Empty,
            result.PushToRemote,
            output,
            token));
    }

    public async Task CheckoutDetachedAsync(RepoTabViewModel tab, string tagName, string sha)
    {
        main.BeginDialog(tab);
        var ok = await dialogs.ConfirmAsync(new ConfirmRequest(
            "Checkout detached",
            $"Switch to detached HEAD at {tagName}?",
            null,
            "Checkout",
            Dangerous: false));
        if (!ok)
        {
            return;
        }

        await operations.RunAsync(
            tab,
            ProgressTitle.For("Checkout detached"),
            (output, token) => tab.CheckoutDetachedAsync(sha, output, token));
    }

    public Task PushAsync(RepoTabViewModel tab, string tagName, string remote) =>
        operations.RunAsync(
            tab,
            ProgressTitle.For("Push tag"),
            (output, token) => tab.PushTagAsync(tagName, remote, output, token),
            kind: ProgressKind.Network);

    public async Task DeleteAsync(RepoTabViewModel tab, string tagName)
    {
        var remote = await tab.ResolveRemoteAsync(main.PushRemote);
        await DeleteAsync(tab, tagName, remote);
    }

    public async Task DeleteAsync(RepoTabViewModel tab, string tagName, string? remote)
    {
        // Read before the question: the remote tag is deleted only while it matches this one.
        var tagId = remote is null ? null : await new TagOps(tab.Session.Runner).ReadIdAsync(tab.RepoPath, tagName);
        main.BeginDialog(tab);
        var result = await dialogs.ShowDeleteTagAsync(new DeleteTagDialogRequest(tagName, remote));
        if (result is null)
        {
            return;
        }

        await operations.RunAsync(
            tab,
            ProgressTitle.For("Delete tag"),
            (output, token) => tab.DeleteTagAsync(
                tagName,
                result.DeleteOnRemote,
                remote ?? string.Empty,
                tagId,
                output,
                token));
    }
}
