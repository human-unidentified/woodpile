using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Tests.App.Fakes;

namespace Woodpile.Tests.App;

public sealed class FileHistoryStreamingTests
{
    private static readonly PathHistoryQuery Query = new("HEAD", "a.txt", IsFolder: false);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(199)]
    [InlineData(200)]
    [InlineData(201)]
    public async Task OpenAsync_StreamsCommittedEntriesInBatches(int count)
    {
        var ui = new ManualUiDispatcher();
        var source = new ScriptedSource();
        var delay = new ManualDelay();
        using var history = Create(ui, source, delay);
        var query = Query;
        var script = source.AddScript(query);
        var commits = MakeCommits(count);
        script.EmitRange(commits);
        script.Complete();
        var events = new List<NotifyCollectionChangedEventArgs>();
        history.Entries.CollectionChanged += (_, e) => events.Add(e);
        var summaries = new List<string>();
        history.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FileHistoryViewModel.Summary))
            {
                lock (summaries)
                {
                    summaries.Add(history.Summary);
                }
            }
        };

        await history.OpenAsync(query).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(query, Assert.Single(source.Queries));
        Assert.Equal("History: a.txt (file)", history.Header);
        Assert.True(history.IsOpen);
        Assert.False(history.IsLoading);
        Assert.True(history.HasReachedEnd);
        Assert.False(history.CanRetry);
        Assert.Equal(FinalSummary(count), history.Summary);
        Assert.Equal(count, history.Entries.Count);
        Assert.Equal(commits.Select(commit => commit.Commit.Sha), history.Entries.Select(entry => entry.Sha));
        if (count > 0)
        {
            Assert.Same(history.Entries[0], history.SelectedEntry);
            Assert.Contains(ProgressSummary(count), summaries);
        }
        else
        {
            Assert.Null(history.SelectedEntry);
        }

        var addEvents = events.Where(change => change.Action == NotifyCollectionChangedAction.Add).ToArray();
        var expectedBatches = count == 0
            ? []
            : Enumerable.Repeat(200, count / 200).Append(count % 200).Where(size => size > 0).ToArray();
        Assert.Equal(expectedBatches, addEvents.Select(change => change.NewItems?.Count ?? 0).ToArray());
        if (count == 0)
        {
            Assert.Empty(addEvents);
        }

        var start = 0;
        foreach (var (change, size) in addEvents.Zip(expectedBatches))
        {
            Assert.Equal(start, change.NewStartingIndex);
            start += size;
        }
    }

    [Theory]
    [InlineData("", true, "History: repository root")]
    [InlineData("src", true, "History: src (folder)")]
    [InlineData("a.txt", false, "History: a.txt (file)")]
    public async Task OpenAsync_Query_SetsHeader(string path, bool isFolder, string expectedHeader)
    {
        var ui = new ManualUiDispatcher();
        var source = new ScriptedSource();
        var delay = new ManualDelay();
        using var history = Create(ui, source, delay);
        var query = new PathHistoryQuery("main", path, isFolder);
        var script = source.AddScript(query);
        script.Complete();

        await history.OpenAsync(query).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(expectedHeader, history.Header);
        Assert.Equal("0 commits", history.Summary);
        Assert.True(history.HasReachedEnd);
        Assert.False(history.IsLoading);
    }

    [Fact]
    public async Task OpenAsync_LegacyPathQuery_UsesLegacyHeaderAndQuery()
    {
        var ui = new ManualUiDispatcher();
        var source = new ScriptedSource();
        var delay = new ManualDelay();
        using var history = Create(ui, source, delay);
        var expectedQuery = new PathHistoryQuery("HEAD", "path.txt", IsFolder: false, Follow: true, FirstParent: false);
        var script = source.AddScript(expectedQuery);
        script.EmitRange(MakeCommits(3));
        script.Complete();

        await history.OpenAsync("path.txt").WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(expectedQuery, Assert.Single(source.Queries));
        Assert.Equal("History: path.txt", history.Header);
        Assert.Equal("3 commits", history.Summary);
        Assert.Equal(3, history.Entries.Count);
    }

    [Fact]
    public async Task PartialBatch_IsPublishedByItsOwnTimer_BeforeEof()
    {
        var ui = new ManualUiDispatcher { Hold = true };
        var source = new ScriptedSource();
        var delay = new ManualDelay();
        using var history = Create(ui, source, delay);
        var script = source.AddScript(Query);
        var commits = MakeCommits(2);
        var open = history.OpenAsync(Query);
        script.Emit(commits[0]);

        var firstDelay = await delay.NextAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(TimeSpan.FromMilliseconds(50), Assert.Single(delay.Intervals));
        Assert.Empty(history.Entries);
        Assert.Equal("Loading...", history.Summary);
        Assert.True(history.IsLoading);
        Assert.False(history.HasReachedEnd);

        await PublishBatchAsync(ui, firstDelay);
        Assert.Equal("1 commit…", history.Summary);
        Assert.Equal(commits[0].Commit.Sha, Assert.Single(history.Entries).Sha);
        Assert.True(history.IsLoading);
        Assert.False(history.HasReachedEnd);
        Assert.False(history.CanRetry);
        Assert.Same(history.Entries[0], history.SelectedEntry);
        Assert.False(open.IsCompleted);

        script.Emit(commits[1]);
        var secondDelay = await delay.NextAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(2, delay.Intervals.Count);
        await PublishBatchAsync(ui, secondDelay);
        Assert.Equal("2 commits…", history.Summary);
        Assert.Equal(2, history.Entries.Count);
        Assert.False(open.IsCompleted);

        ui.Hold = false;
        script.Complete();
        await open.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal("2 commits", history.Summary);
        Assert.False(history.IsLoading);
        Assert.True(history.HasReachedEnd);
        Assert.True(history.IsOpen);
    }

    [Fact]
    public async Task ErrorBeforeBatch_SetRetryState_AndRetryReadsSameQuery()
    {
        var ui = new ManualUiDispatcher();
        var source = new ScriptedSource();
        var delay = new ManualDelay();
        using var history = Create(ui, source, delay);
        var script = source.AddScript(Query);
        script.Fail(new InvalidOperationException("boom"));

        await history.OpenAsync(Query).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Empty(history.Entries);
        Assert.Equal(
            "Could not load the file history. Try again. Details are in the log file.",
            history.Summary);
        Assert.True(history.CanRetry);
        Assert.False(history.IsLoading);
        Assert.False(history.HasReachedEnd);
        Assert.True(history.IsOpen);
        Assert.Null(history.SelectedEntry);

        var retryScript = source.AddScript(Query);
        retryScript.EmitRange(MakeCommits(2));
        retryScript.Complete();
        await history.RetryAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(2, source.Queries.Count);
        Assert.All(source.Queries, query => Assert.Equal(Query, query));
        Assert.Equal(2, history.Entries.Count);
        Assert.Equal("2 commits", history.Summary);
        Assert.False(history.CanRetry);
        Assert.True(history.HasReachedEnd);
        Assert.False(history.IsLoading);
    }

    [Theory]
    [InlineData(1, "1 commit loaded. History is incomplete. Retry.")]
    [InlineData(3, "3 commits loaded. History is incomplete. Retry.")]
    public async Task ErrorAfterBatch_KeepsEntriesAndIncompleteSummary(int count, string expectedSummary)
    {
        var ui = new ManualUiDispatcher();
        var source = new ScriptedSource();
        var delay = new ManualDelay();
        using var history = Create(ui, source, delay);
        var script = source.AddScript(Query);
        script.EmitRange(MakeCommits(count));
        script.Fail(new InvalidOperationException("boom"));

        await history.OpenAsync(Query).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(count, history.Entries.Count);
        Assert.Equal(expectedSummary, history.Summary);
        Assert.True(history.CanRetry);
        Assert.False(history.IsLoading);
        Assert.False(history.HasReachedEnd);
        Assert.True(history.IsOpen);

        var retryScript = source.AddScript(Query);
        retryScript.EmitRange(MakeCommits(2));
        retryScript.Complete();
        await history.RetryAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(2, history.Entries.Count);
        Assert.Equal("2 commits", history.Summary);
        Assert.False(history.CanRetry);
        Assert.True(history.HasReachedEnd);
        Assert.False(history.IsLoading);
    }

    [Fact]
    public async Task Backpressure_StopsProducerWhileUiIsBlocked()
    {
        var ui = new ManualUiDispatcher { Hold = true };
        var source = new ScriptedSource();
        var delay = new ManualDelay();
        using var history = Create(ui, source, delay);
        var script = source.AddScript(Query);
        script.EmitRange(MakeCommits(1000));
        script.Complete();

        var open = history.OpenAsync(Query);
        await ui.WaitForHeldAsync(1).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await script.WaitForReadCountAsync(800).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(800, script.ReadCount);
        Assert.Empty(history.Entries);
        Assert.Equal("Loading...", history.Summary);

        var firstBatch = WaitForSummaryAsync(history, "200 commits…");
        ui.ReleaseOne();
        await firstBatch;
        Assert.Equal(200, history.Entries.Count);

        ui.Hold = false;
        ui.ReleaseAll();
        await open.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(1000, history.Entries.Count);
        Assert.Equal(FinalSummary(1000), history.Summary);
        Assert.False(history.IsLoading);
        Assert.True(history.HasReachedEnd);
    }

    [Fact]
    public async Task Close_AtFullQueue_StopsProducerAndPublisher()
    {
        var ui = new ManualUiDispatcher { Hold = true };
        var source = new ScriptedSource();
        var delay = new ManualDelay();
        using var history = Create(ui, source, delay);
        var script = source.AddScript(Query);
        script.EmitRange(MakeCommits(1000));
        script.Complete();

        var open = history.OpenAsync(Query);
        await ui.WaitForHeldAsync(1).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await script.WaitForReadCountAsync(800).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        history.Close();
        Assert.False(history.IsOpen);
        Assert.Empty(history.Entries);
        Assert.False(history.IsLoading);
        Assert.False(history.HasReachedEnd);
        Assert.False(history.CanRetry);

        ui.Hold = false;
        ui.ReleaseAll();
        await open.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Empty(history.Entries);
        Assert.False(history.IsOpen);
        Assert.False(history.IsLoading);
    }

    [Fact]
    public async Task ReplacingRuns_AppliesOnlyLatestRun()
    {
        var ui = new ManualUiDispatcher { Hold = true };
        var source = new ScriptedSource();
        var delay = new ManualDelay();
        using var history = Create(ui, source, delay);
        var queryA = new PathHistoryQuery("HEAD", "a.txt", IsFolder: false);
        var queryB = new PathHistoryQuery("HEAD", "b.txt", IsFolder: false);
        var queryC = new PathHistoryQuery("HEAD", "c.txt", IsFolder: false);
        var scriptA = source.AddScript(queryA);
        var scriptB = source.AddScript(queryB);
        var scriptC = source.AddScript(queryC);
        scriptA.EmitRange(MakeCommits(200, "a.txt", 0));
        scriptB.EmitRange(MakeCommits(3, "b.txt", 1000));
        scriptB.Complete();
        scriptC.EmitRange(MakeCommits(2, "c.txt", 2000));
        scriptC.Complete();

        var openA = history.OpenAsync(queryA);
        await ui.WaitForHeldAsync(1).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        var openB = history.OpenAsync(queryB);
        var openC = history.OpenAsync(queryC);
        ui.Hold = false;
        ui.ReleaseAll();

        await Task.WhenAll(openA, openB, openC).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        // A replaced run completes without its producer, which can still be on its way to the source.
        await source.WaitForQueriesAsync(3).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(3, source.Queries.Count);
        Assert.Contains(queryA, source.Queries);
        Assert.Contains(queryB, source.Queries);
        Assert.Contains(queryC, source.Queries);
        Assert.Equal(2, history.Entries.Count);
        Assert.All(history.Entries, entry => Assert.Equal("c.txt", entry.Path));
        Assert.Equal("2 commits", history.Summary);
        Assert.True(history.HasReachedEnd);
        Assert.False(history.IsLoading);

        // The replaced run stopped its read, so nothing of it can come later.
        await scriptA.ReaderFinished.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        scriptA.Fail(new InvalidOperationException("late"));
        scriptA.Complete();
        Assert.Equal(2, history.Entries.Count);
        Assert.Equal("2 commits", history.Summary);
        Assert.True(history.HasReachedEnd);
    }

    [Fact]
    public async Task CloseAndDispose_IgnoreLateBatches_AndDisposeIsRepeatable()
    {
        var ui = new ManualUiDispatcher { Hold = true };
        var source = new ScriptedSource();
        var delay = new ManualDelay();
        var history = Create(ui, source, delay);
        var script = source.AddScript(Query);
        script.EmitRange(MakeCommits(200));
        script.Complete();

        var open = history.OpenAsync(Query);
        await ui.WaitForHeldAsync(1).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        history.Close();
        ui.Hold = false;
        ui.ReleaseAll();
        await open.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Empty(history.Entries);
        Assert.False(history.IsOpen);
        Assert.False(history.IsLoading);
        Assert.Equal("Loading...", history.Summary);

        history.Dispose();
        history.Dispose();
        Assert.Empty(history.Entries);
        Assert.False(history.IsLoading);
        Assert.False(history.CanRetry);
        await history.OpenAsync(Query);
        await history.RetryAsync();
    }

    // Runs the UI action on this thread, so all of its changes are visible on return.
    // A wait for one property can resume while the publisher thread is still inside the action.
    private static async Task PublishBatchAsync(ManualUiDispatcher ui, PendingDelay delay)
    {
        delay.Fire();
        await ui.WaitForHeldAsync(1).WaitAsync(TimeSpan.FromSeconds(5));
        ui.ReleaseOne();
    }

    private static FileHistoryViewModel Create(ManualUiDispatcher ui, ScriptedSource source, ManualDelay delay) =>
        new(
            session: null,
            ui,
            syntax: null,
            fileLog: null,
            isCovered: () => false,
            historySource: source.Read,
            batchDelay: delay.Delay,
            clock: () => DateTimeOffset.UnixEpoch);

    private static FileHistoryCommit[] MakeCommits(int count, string path = "a.txt", int start = 0)
    {
        var commits = new FileHistoryCommit[count];
        for (var i = 0; i < count; i++)
        {
            var index = start + i;
            commits[i] = new FileHistoryCommit(
                new Commit(
                    $"{index:D40}",
                    [],
                    $"Author {index}",
                    "author@example.com",
                    DateTimeOffset.UnixEpoch.AddMinutes(index),
                    $"Commit {index}"),
                path);
        }

        return commits;
    }

    private static string ProgressSummary(int count) =>
        count == 1 ? "1 commit…" : $"{count:N0} commits…";

    private static string FinalSummary(int count) =>
        count == 1 ? "1 commit" : $"{count:N0} commits";

    private static Task WaitForSummaryAsync(FileHistoryViewModel history, string expected)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        PropertyChangedEventHandler? handler = null;
        handler = (_, e) =>
        {
            if (e.PropertyName == nameof(FileHistoryViewModel.Summary) && history.Summary == expected)
            {
                history.PropertyChanged -= handler;
                done.TrySetResult();
            }
        };
        history.PropertyChanged += handler;
        if (history.Summary == expected)
        {
            history.PropertyChanged -= handler;
            done.TrySetResult();
        }

        return done.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private sealed class ManualUiDispatcher : IUiDispatcher
    {
        private readonly object _gate = new();
        private readonly Queue<HeldInvocation> _held = new();
        private readonly List<(int Count, TaskCompletionSource Done)> _waiters = [];
        private volatile bool _hold;

        public bool Hold
        {
            get => _hold;
            set => _hold = value;
        }

        public bool CheckAccess() => true;

        public void Post(Action action) => action();

        public void PostInBackground(Action action)
        {
        }

        public Task InvokeAsync(Action action)
        {
            TaskCompletionSource? done = null;
            lock (_gate)
            {
                if (_hold)
                {
                    done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    _held.Enqueue(new HeldInvocation(action, done));
                    foreach (var waiter in _waiters.Where(waiter => _held.Count >= waiter.Count))
                    {
                        waiter.Done.TrySetResult();
                    }

                    _waiters.RemoveAll(waiter => _held.Count >= waiter.Count);
                    return done.Task;
                }
            }

            action();
            return Task.CompletedTask;
        }

        public Task InvokeAsync(Func<Task> action) => action();

        public Task<T> InvokeAsync<T>(Func<T> action) => Task.FromResult(action());

        public IUiTimer CreateTimer(TimeSpan interval, Action tick) =>
            new InlineUiTimer(tick) { Interval = interval };

        public void Observe(Task task, string context)
        {
        }

        public Task WaitForHeldAsync(int count)
        {
            lock (_gate)
            {
                if (_held.Count >= count)
                {
                    return Task.CompletedTask;
                }

                var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _waiters.Add((count, done));
                return done.Task;
            }
        }

        public void ReleaseOne()
        {
            HeldInvocation item;
            lock (_gate)
            {
                if (_held.Count == 0)
                {
                    throw new InvalidOperationException("No held invocation.");
                }

                item = _held.Dequeue();
            }

            try
            {
                item.Action();
                item.Done.TrySetResult();
            }
            catch (Exception exception)
            {
                item.Done.TrySetException(exception);
            }
        }

        public void ReleaseAll()
        {
            while (HeldCount > 0)
            {
                ReleaseOne();
            }
        }

        private int HeldCount
        {
            get
            {
                lock (_gate)
                {
                    return _held.Count;
                }
            }
        }
    }

    private sealed record HeldInvocation(Action Action, TaskCompletionSource Done);

    private sealed class ManualDelay
    {
        private readonly Channel<PendingDelay> _created = Channel.CreateUnbounded<PendingDelay>();
        private readonly object _gate = new();
        private readonly List<TimeSpan> _intervals = [];

        public IReadOnlyList<TimeSpan> Intervals
        {
            get
            {
                lock (_gate)
                {
                    return _intervals.ToArray();
                }
            }
        }

        public Task Delay(TimeSpan interval, CancellationToken token)
        {
            var pending = new PendingDelay(token);
            lock (_gate)
            {
                _intervals.Add(interval);
            }

            _created.Writer.TryWrite(pending);
            return pending.Task;
        }

        public Task<PendingDelay> NextAsync() => _created.Reader.ReadAsync().AsTask();
    }

    private sealed class PendingDelay
    {
        private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly CancellationTokenRegistration _registration;

        public PendingDelay(CancellationToken token)
        {
            _registration = token.Register(
                static state => ((TaskCompletionSource)state!).TrySetCanceled(),
                _done);
        }

        public Task Task => _done.Task;

        public void Fire()
        {
            _registration.Dispose();
            _done.TrySetResult();
        }
    }

    private sealed class ScriptedSource
    {
        private readonly object _gate = new();
        private readonly Dictionary<PathHistoryQuery, Queue<Script>> _scripts = new();
        private readonly List<PathHistoryQuery> _queries = [];
        private int _awaitedQueries;
        private TaskCompletionSource? _queriesReached;

        public IReadOnlyList<PathHistoryQuery> Queries
        {
            get
            {
                lock (_gate)
                {
                    return _queries.ToArray();
                }
            }
        }

        public Task WaitForQueriesAsync(int count)
        {
            lock (_gate)
            {
                if (_queries.Count >= count)
                {
                    return Task.CompletedTask;
                }

                _awaitedQueries = count;
                _queriesReached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                return _queriesReached.Task;
            }
        }

        public Script AddScript(PathHistoryQuery query)
        {
            var script = new Script();
            lock (_gate)
            {
                if (!_scripts.TryGetValue(query, out var queue))
                {
                    queue = new Queue<Script>();
                    _scripts[query] = queue;
                }

                queue.Enqueue(script);
            }

            return script;
        }

        public IAsyncEnumerable<FileHistoryCommit> Read(PathHistoryQuery query, CancellationToken token)
        {
            Script script;
            lock (_gate)
            {
                _queries.Add(query);
                if (_queries.Count >= _awaitedQueries)
                {
                    _queriesReached?.TrySetResult();
                }

                if (!_scripts.TryGetValue(query, out var queue) || queue.Count == 0)
                {
                    throw new InvalidOperationException("No script is queued for the query.");
                }

                script = queue.Dequeue();
            }

            return ReadCore(script, token);
        }

        private static async IAsyncEnumerable<FileHistoryCommit> ReadCore(
            Script script,
            [EnumeratorCancellation] CancellationToken token)
        {
            try
            {
                while (true)
                {
                    var message = await script.ReadAsync(token).ConfigureAwait(false);
                    if (message.IsEnd)
                    {
                        yield break;
                    }

                    if (message.Error is not null)
                    {
                        throw message.Error;
                    }

                    script.MarkRead();
                    yield return message.Commit!;
                }
            }
            finally
            {
                script.FinishReading();
            }
        }
    }

    private sealed class Script
    {
        private readonly Channel<HistoryMessage> _channel = Channel.CreateUnbounded<HistoryMessage>();
        private readonly object _gate = new();
        private int _readCount;
        private int _waitCount;
        private TaskCompletionSource? _waiter;
        private readonly TaskCompletionSource _readerFinished = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task ReaderFinished => _readerFinished.Task;

        public void FinishReading() => _readerFinished.TrySetResult();

        public int ReadCount
        {
            get
            {
                lock (_gate)
                {
                    return _readCount;
                }
            }
        }

        public void Emit(FileHistoryCommit commit) => _channel.Writer.TryWrite(HistoryMessage.Item(commit));

        public void EmitRange(IEnumerable<FileHistoryCommit> commits)
        {
            foreach (var commit in commits)
            {
                Emit(commit);
            }
        }

        public void Complete() => _channel.Writer.TryWrite(HistoryMessage.Completed());

        public void Fail(Exception exception) => _channel.Writer.TryWrite(HistoryMessage.Failure(exception));

        public ValueTask<HistoryMessage> ReadAsync(CancellationToken token) =>
            _channel.Reader.ReadAsync(token);

        public void MarkRead()
        {
            TaskCompletionSource? waiter = null;
            lock (_gate)
            {
                _readCount++;
                if (_readCount >= _waitCount)
                {
                    waiter = _waiter;
                    _waiter = null;
                }
            }

            waiter?.TrySetResult();
        }

        public Task WaitForReadCountAsync(int count)
        {
            lock (_gate)
            {
                if (_readCount >= count)
                {
                    return Task.CompletedTask;
                }

                _waitCount = count;
                _waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                return _waiter.Task;
            }
        }
    }

    private sealed record HistoryMessage(FileHistoryCommit? Commit, Exception? Error, bool IsEnd)
    {
        public static HistoryMessage Item(FileHistoryCommit commit) => new(commit, null, false);

        public static HistoryMessage Failure(Exception error) => new(null, error, false);

        public static HistoryMessage Completed() => new(null, null, true);
    }
}
