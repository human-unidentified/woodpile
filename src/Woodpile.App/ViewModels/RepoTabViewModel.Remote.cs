using Avalonia.Threading;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    public async Task<IReadOnlyList<string>> GetLocalBranchNamesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var refs = await Session.ReadRefsAsync(cancellationToken).ConfigureAwait(false);
            return refs
                .Where(reference => reference.Kind == RefKind.LocalBranch)
                .Select(reference => reference.Name)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (GitException)
        {
            return [];
        }
    }

    public async Task<IReadOnlyList<string>> GetTagNamesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var refs = await Session.ReadRefsAsync(cancellationToken).ConfigureAwait(false);
            return refs
                .Where(reference => reference.Kind == RefKind.Tag)
                .Select(reference => reference.Name)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (GitException)
        {
            return [];
        }
    }

    public async Task<IReadOnlyList<RemoteItem>> GetRemotesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await Session.Runner.RunAsync(
                RepoPath,
                ["remote", "-v"],
                new GitOptions { BackgroundRead = true },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var rawLine in result.StandardOutput.Split('\n'))
            {
                var line = rawLine.TrimEnd('\r');
                var tab = line.IndexOf('\t');
                if (tab < 0)
                {
                    continue;
                }

                var name = line[..tab];
                var rest = line[(tab + 1)..];
                const string fetchSuffix = "(fetch)";
                if (rest.EndsWith(fetchSuffix, StringComparison.Ordinal))
                {
                    map[name] = rest[..^fetchSuffix.Length].Trim();
                }
            }

            return map
                .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                .Select(pair => new RemoteItem(pair.Key, pair.Value))
                .ToList();
        }
        catch (GitException)
        {
            return [];
        }
    }

    public async Task<string?> ResolveRemoteAsync(
        string? preferredRemote = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await new RemoteOps(Session.Runner)
                .ResolveRemoteAsync(RepoPath, preferredRemote, Upstream, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (GitException)
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<string>> ListRemoteHeadsAsync(
        string remote,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await new RemoteOps(Session.Runner).ListRemoteHeadsAsync(RepoPath, remote, cancellationToken).ConfigureAwait(false);
        }
        catch (GitException)
        {
            return [];
        }
    }

    public async Task<IReadOnlyList<string>> GetCachedRemoteBranchNamesAsync(
        string remote,
        CancellationToken cancellationToken = default)
    {
        try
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
        catch (GitException)
        {
            return [];
        }
    }

    public Task<string?> FetchAsync(FetchOptions options, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new RemoteOps(Session.Runner).FetchWithOptionsAsync(RepoPath, options, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> PullAsync(PullOptions options, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(async token =>
        {
            await new RemoteOps(Session.Runner).PullWithOptionsAsync(RepoPath, options, onOutput, cancellationToken: token);
            await RefreshInfoAsync(CancellationToken.None);
        }, cancellationToken);

    public Task<string?> PushAsync(PushOptions options, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new RemoteOps(Session.Runner).PushWithOptionsAsync(RepoPath, options, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> PullAsync(PullStrategy strategy, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new RemoteOps(Session.Runner).PullAsync(RepoPath, strategy, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> MergeBranchAsync(string branchName, MergeMode mode = MergeMode.Default, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(async token =>
        {
            await new MergeOps(Session.Runner).MergeAsync(RepoPath, branchName, mode, onOutput, cancellationToken: token);
            await RefreshInfoAsync(CancellationToken.None);
        }, cancellationToken);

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

    public Task<string?> AbortOperationAsync(Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new MergeOps(Session.Runner).AbortAsync(RepoPath, _repoState, onOutput, cancellationToken: token), cancellationToken);

    public Task<string?> ContinueOperationAsync(Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(async token =>
        {
            var message = _repoState == RepoState.Merging ? CommitMessage : null;
            await new MergeOps(Session.Runner).ContinueAsync(RepoPath, _repoState, onOutput, message, token);
            if (!string.IsNullOrWhiteSpace(message))
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    CommitMessage = string.Empty;
                    _autoFilledMessage = null;
                });
            }
        }, cancellationToken);

    public Task<string?> SkipOperationAsync(Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new MergeOps(Session.Runner).SkipAsync(RepoPath, _repoState, onOutput, cancellationToken: token), cancellationToken);

    public Task<IReadOnlyList<string>> ReadFilesWithConflictMarkersAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken = default) =>
        new MergeOps(Session.Runner).ReadFilesWithConflictMarkersAsync(RepoPath, paths, cancellationToken);

    public Task<bool> HasConflictMarkersAsync(string path, CancellationToken cancellationToken = default) =>
        new MergeOps(Session.Runner).HasConflictMarkersAsync(RepoPath, path, cancellationToken);

    public Task<ConflictSides> ReadConflictSidesAsync(string path, CancellationToken cancellationToken = default) =>
        new MergeOps(Session.Runner).ReadConflictSidesAsync(RepoPath, path, cancellationToken);

    public Task<string?> ResolveConflictAsync(string path, string action, bool allowConflictMarkers = false, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token =>
        {
            var operations = new MergeOps(Session.Runner);
            return action switch
            {
                "ours" => operations.TakeOursAsync(RepoPath, path, token),
                "theirs" => operations.TakeTheirsAsync(RepoPath, path, token),
                _ => operations.MarkResolvedAsync(RepoPath, path, allowConflictMarkers, token),
            };
        }, cancellationToken);

    public Task<string?> UnresolveConflictAsync(string path, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new MergeOps(Session.Runner).MarkUnresolvedAsync(RepoPath, path, token), cancellationToken);

    public Task<string?> CherryPickAsync(string sha, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new MergeOps(Session.Runner).CherryPickAsync(RepoPath, sha, onOutput, token), cancellationToken);

    public Task<string?> RevertAsync(string sha, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new MergeOps(Session.Runner).RevertAsync(RepoPath, sha, onOutput, token), cancellationToken);

    public Task<string?> ResetAsync(string sha, ResetMode mode, Action<string>? onOutput = null, CancellationToken cancellationToken = default) =>
        ExecuteAndRefreshAsync(token => new RewriteOps(Session.Runner).ResetWithBackupAsync(RepoPath, sha, mode, token), cancellationToken);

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
