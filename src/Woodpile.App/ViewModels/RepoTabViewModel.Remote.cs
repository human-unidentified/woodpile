using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    public async Task<IReadOnlyList<string>> GetLocalBranchNamesAsync(CancellationToken cancellationToken = default)
    {
        var refs = await Session.ReadRefsAsync(cancellationToken).ConfigureAwait(false);
        return refs
            .Where(reference => reference.Kind == RefKind.LocalBranch)
            .Select(reference => reference.Name)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<IReadOnlyList<string>> GetTagNamesAsync(CancellationToken cancellationToken = default)
    {
        var refs = await Session.ReadRefsAsync(cancellationToken).ConfigureAwait(false);
        return refs
            .Where(reference => reference.Kind == RefKind.Tag)
            .Select(reference => reference.Name)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<IReadOnlyList<RemoteItem>> GetRemotesAsync(CancellationToken cancellationToken = default)
    {
        var remotes = await new RemoteOps(Session.Runner).ListAsync(RepoPath, cancellationToken).ConfigureAwait(false);
        _remoteNames = remotes.Select(remote => remote.Name).ToList();
        return remotes.Select(remote => new RemoteItem(remote.Name, remote.Url)).ToList();
    }

    // A menu must open without a git call, so it uses the remotes of the last read.
    private IReadOnlyList<string> _remoteNames = [];

    public (string Remote, string Branch)? SplitKnownRemoteBranch(string name) => RemoteBranchName.Split(_remoteNames, name);

    public async Task<(string Remote, string Branch)?> SplitRemoteBranchAsync(string name) =>
        RemoteBranchName.Split((await GetRemotesAsync()).Select(remote => remote.Name), name);

    public Task<string?> ResolveRemoteAsync(
        string? preferredRemote = null,
        CancellationToken cancellationToken = default) =>
        new RemoteOps(Session.Runner).ResolveRemoteAsync(RepoPath, preferredRemote, Upstream, cancellationToken);

    public Task<IReadOnlyList<string>> ListRemoteHeadsAsync(
        string remote,
        CancellationToken cancellationToken = default) =>
        new RemoteOps(Session.Runner).ListRemoteHeadsAsync(RepoPath, remote, cancellationToken);

    public async Task<IReadOnlyList<string>> GetCachedRemoteBranchNamesAsync(
        string remote,
        CancellationToken cancellationToken = default)
    {
        var refs = await Session.ReadRefsAsync(cancellationToken).ConfigureAwait(false);
        var prefix = remote + "/";
        return refs
            .Where(reference => reference.Kind == RefKind.RemoteBranch
                && reference.Name.StartsWith(prefix, StringComparison.Ordinal)
                && !reference.Name.EndsWith("/HEAD", StringComparison.Ordinal))
            .Select(reference => reference.Name[prefix.Length..])
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();
    }

    private async Task<int> CountRemotesAsync() => (await GetRemotesAsync()).Count;

    public Task<string?> FetchAsync(FetchOptions options, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        AutoFetchState.ClearAfterAsync(ExecuteAndRefreshAsync(token => new RemoteOps(Session.Runner).FetchWithOptionsAsync(RepoPath, options, onOutput, cancellationToken: token), cancellationToken), options.AllRemotes, CountRemotesAsync);

    public Task<string?> PullAsync(PullOptions options, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        AutoFetchState.ClearAfterAsync(ExecuteAndRefreshAsync(token => new RemoteOps(Session.Runner).PullWithOptionsAsync(RepoPath, options, onOutput, cancellationToken: token), cancellationToken), false, CountRemotesAsync);

    public Task<string?> PushAsync(PushOptions options, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new RemoteOps(Session.Runner).PushWithOptionsAsync(RepoPath, options, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> PullAsync(PullStrategy strategy, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        AutoFetchState.ClearAfterAsync(ExecuteAndRefreshAsync(token => new RemoteOps(Session.Runner).PullAsync(RepoPath, strategy, onOutput, cancellationToken: token), cancellationToken), false, CountRemotesAsync);

    public Task<string?> MergeBranchAsync(string branchName, MergeMode mode = MergeMode.Default, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new MergeOps(Session.Runner).MergeAsync(RepoPath, branchName, mode, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> RebaseBranchAsync(string branchName, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            token => new MergeOps(Session.Runner).RebaseAsync(RepoPath, branchName, onOutput, cancellationToken: token),
            cancellationToken);

    public Task<string?> FastForwardBranchAsync(
        string remote,
        string remoteBranch,
        string localBranch,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            token => new RemoteOps(Session.Runner).FastForwardAsync(RepoPath, remote, remoteBranch, localBranch, onOutput, cancellationToken: token),
            cancellationToken);

    public Task<string?> TrackBranchAsync(
        string branchName,
        string upstream,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            token => new BranchOps(Session.Runner).TrackAsync(RepoPath, branchName, upstream, onOutput, cancellationToken: token),
            cancellationToken);

    public Task<string?> UntrackBranchAsync(
        string branchName,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            token => new BranchOps(Session.Runner).UntrackAsync(RepoPath, branchName, onOutput, cancellationToken: token),
            cancellationToken);

    public Task<string?> CreateTagAsync(
        string tagName,
        string? sha,
        string? message,
        string remote,
        bool pushToRemote,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            async token =>
            {
                var operations = new TagOps(Session.Runner);
                await operations.CreateAsync(RepoPath, tagName, sha, message, onOutput, cancellationToken: token);
                if (pushToRemote)
                {
                    await operations.PushAsync(RepoPath, remote, tagName, onOutput, cancellationToken: token);
                }
            },
            cancellationToken);

    public Task<string?> PushTagAsync(
        string tagName,
        string remote,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            token => new TagOps(Session.Runner).PushAsync(RepoPath, remote, tagName, onOutput, cancellationToken: token),
            cancellationToken);

    public Task<string?> DeleteTagAsync(
        string tagName,
        bool alsoDeleteOnRemote,
        string remote,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            async token =>
            {
                var operations = new TagOps(Session.Runner);
                await operations.DeleteAsync(RepoPath, tagName, onOutput, cancellationToken: token);
                if (alsoDeleteOnRemote)
                {
                    await operations.DeleteRemoteAsync(RepoPath, remote, tagName, onOutput, cancellationToken: token);
                }
            },
            cancellationToken);

    public Task<string?> DeleteBranchAsync(string branchName, bool force = false, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new BranchOps(Session.Runner).DeleteAsync(RepoPath, branchName, force, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> RenameBranchAsync(string oldName, string newName, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new BranchOps(Session.Runner).RenameAsync(RepoPath, oldName, newName, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> AbortOperationAsync(OperationIdentity shown, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        RunOnOperationAsync(shown, token => new MergeOps(Session.Runner).AbortAsync(RepoPath, shown.State, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> ContinueOperationAsync(OperationIdentity shown, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        RunOnOperationAsync(shown, async token =>
        {
            var message = shown.State == RepoState.Merging ? CommitMessage : null;
            await new MergeOps(Session.Runner).ContinueAsync(RepoPath, shown.State, onOutput, message, token);
            if (!string.IsNullOrWhiteSpace(message))
            {
                await _ui.InvokeAsync(() =>
                {
                    CommitMessage = string.Empty;
                    _autoFilledMessage = null;
                });
            }
        }, cancellationToken);

    public Task<string?> SkipOperationAsync(OperationIdentity shown, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        RunOnOperationAsync(shown, token => new MergeOps(Session.Runner).SkipAsync(RepoPath, shown.State, onOutput, cancellationToken: token), cancellationToken);

    public Task<IReadOnlyList<string>> ReadFilesWithConflictMarkersAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken = default) =>
        new MergeOps(Session.Runner).ReadFilesWithConflictMarkersAsync(RepoPath, paths, cancellationToken);

    public Task<bool> HasConflictMarkersAsync(string path, CancellationToken cancellationToken = default) =>
        new MergeOps(Session.Runner).HasConflictMarkersAsync(RepoPath, path, cancellationToken);

    public Task<ConflictSides> ReadConflictSidesAsync(string path, CancellationToken cancellationToken = default) =>
        new MergeOps(Session.Runner).ReadConflictSidesAsync(RepoPath, path, cancellationToken);

    public Task<string?> TakeConflictSideAsync(string path, bool ours, OperationIdentity shown, CancellationToken cancellationToken = default) =>
        RunOnOperationAsync(
            shown,
            token => ours
                ? new MergeOps(Session.Runner).TakeOursAsync(RepoPath, path, token)
                : new MergeOps(Session.Runner).TakeTheirsAsync(RepoPath, path, token),
            cancellationToken);

    public Task<string?> MarkConflictResolvedAsync(string path, OperationIdentity shown, bool allowConflictMarkers = false, CancellationToken cancellationToken = default) =>
        RunOnOperationAsync(
            shown,
            token => new MergeOps(Session.Runner).MarkResolvedAsync(RepoPath, path, allowConflictMarkers, token),
            cancellationToken);

    public Task<string?> UnresolveConflictAsync(string path, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new MergeOps(Session.Runner).MarkUnresolvedAsync(RepoPath, path, token), cancellationToken);

    public Task<string?> CherryPickAsync(string sha, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new MergeOps(Session.Runner).CherryPickAsync(RepoPath, sha, onOutput, token), cancellationToken);

    public Task<string?> RevertAsync(string sha, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new MergeOps(Session.Runner).RevertAsync(RepoPath, sha, onOutput, token), cancellationToken);

    public Task<string?> ResetAsync(string sha, ResetMode mode, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new RewriteOps(Session.Runner).ResetWithBackupAsync(RepoPath, sha, mode, token), cancellationToken);

    public Task<ResetScan> ScanHardResetAsync(string sha) => new HardResetOps(Session, _platformShell).ScanAsync(sha);

    /// <param name="untracked">The untracked files that the question showed.</param>
    public Task<string?> ResetHardAsync(string sha, IReadOnlyList<string> untracked, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            token => Task.Run(() => new HardResetOps(Session, _platformShell).ResetAsync(sha, untracked, token), token),
            cancellationToken);

    public Task<string?> CheckoutRemoteAsLocalAsync(
        string localBranchName,
        string remoteBranchName,
        Action<string>? onOutput = null,
        bool track = true,
        CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            token => new BranchOps(Session.Runner).CheckoutRemoteAsLocalAsync(RepoPath, localBranchName, remoteBranchName, track, token),
            cancellationToken);

    public Task<string?> DeleteRemoteBranchAsync(
        string remote,
        string branchName,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(
            token => new RemoteOps(Session.Runner).DeleteBranchAsync(RepoPath, remote, branchName, onOutput, cancellationToken: token),
            cancellationToken);

    public Task<string?> CheckoutDetachedAsync(string sha, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new MergeOps(Session.Runner).CheckoutDetachedAsync(RepoPath, sha, token), cancellationToken);
}
