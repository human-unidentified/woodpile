using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels.Flows;

/// <summary>Opens Browse files from the main window with a commit source captured before any wait.</summary>
public sealed class RepoBrowserFileFlow
{
    private readonly Func<long> _reserveVersion;
    private readonly Action<RepoTabViewModel, BrowserOpenRequest, long> _open;

    public RepoBrowserFileFlow(Func<long> reserveVersion, Action<RepoTabViewModel, BrowserOpenRequest, long> open)
    {
        _reserveVersion = reserveVersion;
        _open = open;
    }

    public Task OpenAtCommitAsync(RepoTabViewModel tab, string commitSha)
    {
        if (tab.IsClosed || commitSha.Length == 0)
        {
            return Task.CompletedTask;
        }

        var version = _reserveVersion();
        _open(tab, new BrowserOpenRequest(BrowserReference.Snapshot(commitSha)), version);
        return Task.CompletedTask;
    }

    public Task OpenFileHistoryAtCommitAsync(
        RepoTabViewModel tab,
        string commitSha,
        string path,
        TreeEntryKind kind = TreeEntryKind.Blob)
    {
        if (tab.IsClosed || commitSha.Length == 0 || path.Length == 0)
        {
            return Task.CompletedTask;
        }

        var version = _reserveVersion();
        _open(
            tab,
            new BrowserOpenRequest(
                BrowserReference.Snapshot(commitSha), path, kind, BrowserDetailMode.History),
            version);
        return Task.CompletedTask;
    }

    public Task OpenFileHistoryFromWorkingCopyAsync(
        RepoTabViewModel tab,
        string path,
        TreeEntryKind kind = TreeEntryKind.Blob,
        CancellationToken cancellationToken = default) =>
        OpenFileHistoryAtHeadAsync(tab, path, kind, cancellationToken);

    public Task OpenFileHistoryFromOverlayAsync(RepoTabViewModel tab, CancellationToken cancellationToken = default)
    {
        if (tab.IsClosed || cancellationToken.IsCancellationRequested)
        {
            return Task.CompletedTask;
        }

        var history = tab.FileHistory;
        var path = history.CurrentPath;
        if (path.Length == 0)
        {
            return Task.CompletedTask;
        }

        if (history.FixedCommitSha is { } sha)
        {
            return OpenFileHistoryAtCommitAsync(tab, sha, path, history.CurrentKind);
        }

        return OpenFileHistoryAtHeadAsync(tab, path, history.CurrentKind, cancellationToken);
    }

    private async Task OpenFileHistoryAtHeadAsync(
        RepoTabViewModel tab,
        string path,
        TreeEntryKind kind,
        CancellationToken cancellationToken)
    {
        if (tab.IsClosed || path.Length == 0 || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var version = _reserveVersion();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var closed = false;
        void OnClosed()
        {
            closed = true;
            cancellation.Cancel();
        }

        tab.Closed += OnClosed;
        HeadInfo head;
        try
        {
            head = await tab.Session.ReadHeadAsync(cancellation.Token);
        }
        catch (OperationCanceledException) when (closed || cancellationToken.IsCancellationRequested)
        {
            return;
        }
        finally
        {
            tab.Closed -= OnClosed;
        }

        if (closed || cancellationToken.IsCancellationRequested || tab.IsClosed)
        {
            return;
        }

        var reference = head.Sha is { Length: > 0 } sha
            ? BrowserReference.Snapshot(sha)
            : BrowserReference.FromHead(head);
        _open(tab, new BrowserOpenRequest(reference, path, kind, BrowserDetailMode.History), version);
    }
}
