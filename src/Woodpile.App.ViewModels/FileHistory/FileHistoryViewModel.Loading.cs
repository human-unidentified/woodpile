using System.Threading.Channels;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;
using Woodpile.Platform.Text;

namespace Woodpile.App.ViewModels;

public sealed partial class FileHistoryViewModel
{
    private const int BatchSize = 200;
    private static readonly TimeSpan BatchInterval = TimeSpan.FromMilliseconds(50);

    private readonly Func<PathHistoryQuery, CancellationToken, IAsyncEnumerable<FileHistoryCommit>>? _historySource;
    private readonly Func<TimeSpan, CancellationToken, Task> _batchDelay;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Func<string, Exception, string> _describeError;
    private long _loadVersion;
    private LoadRun? _activeRun;
    private PathHistoryQuery? _lastQuery;
    private string? _lastLegacyHeader;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _hasReachedEnd;

    [ObservableProperty]
    private bool _canRetry;

    /// <param name="isCovered">True while another view hides the diff.</param>
    public FileHistoryViewModel(
        RepoSession session,
        IUiDispatcher ui,
        SyntaxService syntax,
        FileLog? fileLog,
        Func<bool> isCovered)
        : this(session, ui, syntax, fileLog, isCovered, historySource: null)
    {
    }

    internal FileHistoryViewModel(
        RepoSession? session,
        IUiDispatcher ui,
        SyntaxService? syntax,
        FileLog? fileLog,
        Func<bool> isCovered,
        Func<PathHistoryQuery, CancellationToken, IAsyncEnumerable<FileHistoryCommit>>? historySource,
        Func<TimeSpan, CancellationToken, Task>? batchDelay = null,
        Func<DateTimeOffset>? clock = null,
        Func<string, string?, string?, DiffWhitespace, PatchReadBudget, CancellationToken, Task<BoundedDiffResult>>? commitDiff = null,
        Func<string, string, string?, string?, DiffWhitespace, PatchReadBudget, CancellationToken, Task<BoundedDiffResult>>? comparisonDiff = null,
        Func<string, Exception, string>? describeError = null,
        Func<string, CancellationToken, Task<IReadOnlyList<FileChange>>>? commitChanges = null,
        Func<string, string, CancellationToken, Task<IReadOnlyList<FileChange>>>? comparisonChanges = null,
        Func<PatchReadBudget>? createBudget = null)
    {
        _session = session;
        _ui = ui;
        _syntax = syntax;
        _fileLog = fileLog;
        _isCovered = isCovered;
        _historySource = historySource;
        _batchDelay = batchDelay ?? Task.Delay;
        _clock = clock ?? (() => DateTimeOffset.Now);
        _commitDiff = commitDiff;
        _comparisonDiff = comparisonDiff;
        _describeError = describeError ?? ((summary, error) => UiErrors.Failed(_fileLog, summary, error));
        _commitChanges = commitChanges;
        _comparisonChanges = comparisonChanges;
        _createBudget = createBudget ?? (() => LargeDiffState.CreateBudget(showsAll: false));
    }

    public Task OpenAsync(string path, bool isSubmodule = false) =>
        StartLoad(
            new PathHistoryQuery("HEAD", path, IsFolder: false, Follow: true, FirstParent: false, IsSubmodule: isSubmodule),
            path,
            restoreState: null);

    public Task OpenAsync(PathHistoryQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return StartLoad(query, legacyHeaderPath: null, restoreState: null);
    }

    public Task RetryAsync()
    {
        if (_disposed || _lastQuery is not { } query)
        {
            return Task.CompletedTask;
        }

        var restore = CaptureRestoreState();
        return StartLoad(query, _lastLegacyHeader, restore);
    }

    private Task StartLoad(
        PathHistoryQuery query,
        string? legacyHeaderPath,
        FileHistoryRestoreState? restoreState,
        BlamePinRequest? pinRequest = null)
    {
        if (_disposed)
        {
            return Task.CompletedTask;
        }

        CancelActiveRun();
        ResetDiffForContext();
        ClearBlamePin(notify: true);
        _currentQuery = query;
        _legacyFormat = legacyHeaderPath is not null;
        _suspended = false;
        _lastQuery = query;
        _lastLegacyHeader = legacyHeaderPath;
        ResetSelectionForLoad(restoreState);

        var cancellation = new CancellationTokenSource();
        var run = new LoadRun(++_loadVersion, query, cancellation)
        {
            AutoSelectAllowed = restoreState is null && pinRequest is null,
            SelectionIntentAtStart = _selectionIntentVersion,
        };
        _activeRun = run;

        Header = HeaderFor(query, legacyHeaderPath);
        Summary = "Loading...";
        IsLoading = true;
        HasReachedEnd = false;
        CanRetry = false;
        DiffHeader = ZeroHeader();
        Entries.Replace([]);
        IsOpen = true;
        OnPropertyChanged(nameof(CanSelectFirst));
        NotifyBrowserActionChanged();

        var pinTask = pinRequest is null
            ? Task.CompletedTask
            : ApplyBlamePinAsync(pinRequest.Commit, query, pinRequest.Previous, pinRequest.Token);

        run.Producer = Task.Run(() => ProduceAsync(run));
        _ = RunPublisherAsync(run);
        return pinRequest is null || pinTask.IsCompletedSuccessfully
            ? run.Completion.Task
            : WaitForLoadAndPinAsync(run.Completion.Task, pinTask);
    }

    private static async Task WaitForLoadAndPinAsync(Task load, Task pin)
    {
        await Task.WhenAll(load, pin);
    }

    private static string HeaderFor(PathHistoryQuery query, string? legacyHeaderPath)
    {
        if (legacyHeaderPath is not null)
        {
            return $"History: {DisplayText.EscapeForDisplay(legacyHeaderPath)}";
        }

        if (query.Path.Length == 0)
        {
            return "History: repository root";
        }

        var path = DisplayText.EscapeForDisplay(query.Path);
        return $"History: {path} ({NodeNoun(query)})";
    }

    private static string NodeNoun(PathHistoryQuery query) =>
        query.IsFolder ? "folder" : query.IsSubmodule ? "submodule" : "file";

    private IAsyncEnumerable<FileHistoryCommit> ReadHistoryAsync(PathHistoryQuery query, CancellationToken token) =>
        _historySource is not null
            ? _historySource(query, token)
            : new FileHistoryOps(_session!.Runner).ReadHistoryAsync(_session.RepoPath, query, token);

    private async Task ProduceAsync(LoadRun run)
    {
        var writer = run.Batches.Writer;
        var token = run.Token;
        IAsyncEnumerator<FileHistoryCommit>? enumerator = null;
        Task<bool>? pendingMove = null;
        CancellationTokenSource? timerCts = null;
        Task? timerTask = null;
        List<FileHistoryEntry>? batch = null;
        try
        {
            var source = ReadHistoryAsync(run.Query, token);
            enumerator = source.GetAsyncEnumerator(token);

            while (true)
            {
                token.ThrowIfCancellationRequested();

                if (batch is { Count: > 0 } && timerTask is { IsCompleted: true })
                {
                    await writer.WriteAsync(batch, token).ConfigureAwait(false);
                    batch = null;
                    DisposeTimer(ref timerCts, ref timerTask);
                    continue;
                }

                if (batch is null)
                {
                    if (pendingMove is null)
                    {
                        pendingMove = enumerator.MoveNextAsync().AsTask();
                    }

                    var hasNext = await WaitForMoveAsync(pendingMove, run).ConfigureAwait(false);
                    pendingMove = null;
                    if (!hasNext)
                    {
                        break;
                    }

                    batch = new List<FileHistoryEntry>(BatchSize) { ToEntry(enumerator.Current) };
                    timerCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                    timerTask = _batchDelay(BatchInterval, timerCts.Token);
                    continue;
                }

                if (timerTask is { IsCompleted: true })
                {
                    await writer.WriteAsync(batch, token).ConfigureAwait(false);
                    batch = null;
                    DisposeTimer(ref timerCts, ref timerTask);
                    continue;
                }

                if (pendingMove is null)
                {
                    pendingMove = enumerator.MoveNextAsync().AsTask();
                }

                if (pendingMove.IsCompleted)
                {
                    var hasNext = await pendingMove.ConfigureAwait(false);
                    pendingMove = null;
                    if (!hasNext)
                    {
                        await writer.WriteAsync(batch, token).ConfigureAwait(false);
                        batch = null;
                        break;
                    }

                    batch.Add(ToEntry(enumerator.Current));
                    if (batch.Count == BatchSize)
                    {
                        await writer.WriteAsync(batch, token).ConfigureAwait(false);
                        batch = null;
                        CancelTimer(ref timerCts, ref timerTask);
                    }

                    continue;
                }

                var completed = await Task.WhenAny(pendingMove, timerTask!, run.Cancelled.Task).ConfigureAwait(false);
                if (ReferenceEquals(completed, run.Cancelled.Task))
                {
                    token.ThrowIfCancellationRequested();
                }

                if (ReferenceEquals(completed, timerTask))
                {
                    await writer.WriteAsync(batch, token).ConfigureAwait(false);
                    batch = null;
                    DisposeTimer(ref timerCts, ref timerTask);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            CancelTimer(ref timerCts, ref timerTask);
            if (!token.IsCancellationRequested)
            {
                if (batch is { Count: > 0 })
                {
                    try
                    {
                        await writer.WriteAsync(batch, token).ConfigureAwait(false);
                        batch = null;
                    }
                    catch (Exception)
                    {
                    }
                }

                if (!token.IsCancellationRequested)
                {
                    run.Error = exception;
                }
            }
        }
        finally
        {
            CancelTimer(ref timerCts, ref timerTask);
            if (pendingMove is not null)
            {
                ObserveFault(pendingMove);
            }

            if (enumerator is not null)
            {
                if (pendingMove is { IsCompleted: false })
                {
                    _ = DisposeEnumeratorAfterMoveAsync(enumerator, pendingMove);
                }
                else
                {
                    await DisposeEnumeratorAsync(enumerator).ConfigureAwait(false);
                }
            }

            writer.TryComplete();
            ReleaseRun(run);
        }
    }

    private async Task RunPublisherAsync(LoadRun run)
    {
        try
        {
            await foreach (var batch in run.Batches.Reader.ReadAllAsync(run.Token).ConfigureAwait(false))
            {
                await _ui.InvokeAsync(() => ApplyBatch(run, batch));
            }

            await run.Producer.ConfigureAwait(false);
            if (run.Error is { } error)
            {
                await _ui.InvokeAsync(() => ApplyError(run, error));
            }
            else
            {
                await _ui.InvokeAsync(() => ApplyComplete(run));
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            run.Completion.TrySetException(exception);
            return;
        }
        finally
        {
            run.Completion.TrySetResult();
            ReleaseRun(run);
        }
    }

    private void ApplyBatch(LoadRun run, IReadOnlyList<FileHistoryEntry> batch)
    {
        if (!IsCurrent(run))
        {
            return;
        }

        Entries.AddRange(batch);
        Summary = ProgressSummary(Entries.Count);
        OnBatchSelection(run);
    }

    private void ApplyComplete(LoadRun run)
    {
        if (!IsCurrent(run))
        {
            return;
        }

        IsLoading = false;
        HasReachedEnd = true;
        CanRetry = false;
        Summary = FinalSummary(Entries.Count);
        OnLoadCompleteSelection();
    }

    private void ApplyError(LoadRun run, Exception error)
    {
        if (!IsCurrent(run))
        {
            return;
        }

        IsLoading = false;
        HasReachedEnd = false;
        CanRetry = true;
        var failed = _describeError("Could not load the file history. Try again.", error);
        Summary = Entries.Count == 0 ? failed : IncompleteSummary(Entries.Count);
        OnLoadErrorSelection();
    }

    private bool IsCurrent(LoadRun run) =>
        !_disposed
        && ReferenceEquals(_activeRun, run)
        && run.Id == _loadVersion
        && !run.Token.IsCancellationRequested;

    private void CancelActiveRun()
    {
        var run = _activeRun;
        _activeRun = null;
        _loadVersion++;
        if (run is null)
        {
            return;
        }

        try
        {
            run.Cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void ReleaseRun(LoadRun run)
    {
        if (Interlocked.Decrement(ref run.References) != 0)
        {
            return;
        }

        run.CancellationRegistration.Dispose();
        run.Cancellation.Dispose();
    }

    public void Close()
    {
        CancelActiveRun();
        CancellationSources.CancelAndDispose(ref _diffCancellation);
        StopStaleTimer();
        _contextVersion++;
        _diffVersion++;
        _lastQuery = null;
        _lastLegacyHeader = null;
        _suspended = false;
        ClearBlamePin(notify: true);
        ResetSelectionState();
        IsLoading = false;
        HasReachedEnd = false;
        CanRetry = false;
        Entries.Replace([]);
        DiffHeader = ZeroHeader();
        DiffLines = null;
        DiffHiddenNotice = null;
        IsDiffOutdated = false;
        IsOpen = false;
        OnPropertyChanged(nameof(CanSelectFirst));
        NotifyBrowserActionChanged();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CancelActiveRun();
        CancellationSources.CancelAndDispose(ref _diffCancellation);
        StopStaleTimer();
        _contextVersion++;
        _diffVersion++;
        _lastQuery = null;
        _lastLegacyHeader = null;
        _currentQuery = null;
        _suspended = false;
        ClearBlamePin(notify: true);
        ResetSelectionState();
        IsLoading = false;
        HasReachedEnd = false;
        CanRetry = false;
        Entries.Release();
        DiffHeader = string.Empty;
        DiffLines = null;
        DiffHiddenNotice = null;
        IsDiffOutdated = false;
        IsOpen = false;
        OnPropertyChanged(nameof(CanSelectFirst));
        NotifyBrowserActionChanged();
    }

    private FileHistoryEntry ToEntry(FileHistoryCommit item)
    {
        var commit = item.Commit;
        var shortSha = ShaText.ShortSha(commit.Sha);
        return new FileHistoryEntry(
            commit.Sha,
            shortSha,
            commit.Subject,
            commit.AuthorName,
            RelativeDateFormatter.Format(commit.AuthorDate, _clock()),
            commit.AuthorDate,
            item.Path,
            item.OldPath);
    }

    private static string ProgressSummary(int count) =>
        count == 1 ? "1 commit…" : $"{count:N0} commits…";

    private static string FinalSummary(int count) =>
        count == 1 ? "1 commit" : $"{count:N0} commits";

    private static string IncompleteSummary(int count) =>
        count == 1
            ? "1 commit loaded. History is incomplete. Retry."
            : $"{count:N0} commits loaded. History is incomplete. Retry.";

    private static async Task<bool> WaitForMoveAsync(Task<bool> move, LoadRun run)
    {
        if (move.IsCompleted)
        {
            return await move.ConfigureAwait(false);
        }

        var completed = await Task.WhenAny(move, run.Cancelled.Task).ConfigureAwait(false);
        if (ReferenceEquals(completed, run.Cancelled.Task))
        {
            run.Token.ThrowIfCancellationRequested();
        }

        return await move.ConfigureAwait(false);
    }

    private static void CancelTimer(ref CancellationTokenSource? cts, ref Task? task)
    {
        var currentCts = cts;
        var currentTask = task;
        cts = null;
        task = null;
        if (currentCts is not null)
        {
            try
            {
                currentCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            currentCts.Dispose();
        }

        ObserveFault(currentTask);
    }

    private static void DisposeTimer(ref CancellationTokenSource? cts, ref Task? task)
    {
        var currentCts = cts;
        var currentTask = task;
        cts = null;
        task = null;
        currentCts?.Dispose();
        ObserveFault(currentTask);
    }

    private static void ObserveFault(Task? task)
    {
        if (task is null)
        {
            return;
        }

        if (task.IsFaulted)
        {
            _ = task.Exception;
            return;
        }

        if (!task.IsCompleted)
        {
            _ = task.ContinueWith(
                static completed => _ = completed.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    private static async Task DisposeEnumeratorAsync(IAsyncEnumerator<FileHistoryCommit> enumerator)
    {
        try
        {
            await enumerator.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
        }
    }

    private static async Task DisposeEnumeratorAfterMoveAsync(
        IAsyncEnumerator<FileHistoryCommit> enumerator,
        Task pendingMove)
    {
        try
        {
            await pendingMove.ConfigureAwait(false);
        }
        catch (Exception)
        {
        }

        await DisposeEnumeratorAsync(enumerator).ConfigureAwait(false);
    }

    private sealed class LoadRun
    {
        public LoadRun(long id, PathHistoryQuery query, CancellationTokenSource cancellation)
        {
            Id = id;
            Query = query;
            Cancellation = cancellation;
            CancellationRegistration = cancellation.Token.Register(
                static state => ((TaskCompletionSource)state!).TrySetResult(),
                Cancelled);
        }

        public long Id { get; }

        public PathHistoryQuery Query { get; }

        public CancellationTokenSource Cancellation { get; }

        public CancellationTokenRegistration CancellationRegistration { get; }

        public CancellationToken Token => Cancellation.Token;

        public TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Channel<IReadOnlyList<FileHistoryEntry>> Batches { get; } =
            Channel.CreateBounded<IReadOnlyList<FileHistoryEntry>>(new BoundedChannelOptions(2)
            {
                SingleWriter = true,
                SingleReader = true,
                FullMode = BoundedChannelFullMode.Wait,
            });

        public TaskCompletionSource Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int References = 2;

        public Task Producer { get; set; } = Task.CompletedTask;

        public Exception? Error { get; set; }

        public bool AutoSelectionDone { get; set; }

        public bool AutoSelectAllowed { get; set; }

        public int SelectionIntentAtStart { get; set; }
    }
}
