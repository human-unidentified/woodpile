using Woodpile.App.Highlighting;
using Woodpile.App.Highlighting.TextMate;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Tests.App.Fakes;

namespace Woodpile.Tests.App.Syntax;

public sealed class SyntaxServiceTests
{
    private readonly InlineUiDispatcher _ui = new();
    private readonly FakeLoader _loader = new();
    private readonly List<string> _warnings = [];
    private readonly SyntaxService _service;

    public SyntaxServiceTests() => _service = new SyntaxService(_ui, _loader, _warnings.Add);

    [Fact]
    public async Task Show_StartsAtOnce()
    {
        var diff = Attach("a.cs");
        var changes = 0;
        diff.Changed += () => changes++;

        diff.Show(0, 0);

        var call = await _loader.NextCallAsync();
        call.Complete();
        await _ui.WaitForObservedAsync();

        Assert.Equal(1, changes);
        Assert.NotNull(diff.ColorsOf(0));
        Assert.Equal(SyntaxService.Delay, Assert.Single(_ui.Timers).Interval);
    }

    [Fact]
    public async Task HeldKey_StartsOnlyTheFirstAndTheLastDiff()
    {
        var shown = Attach("file0.cs");
        shown.Show(0, 0);
        var first = await _loader.NextCallAsync();
        for (var i = 1; i < 40; i++)
        {
            shown.Hide();
            shown = Attach($"file{i}.cs");
            shown.Show(0, 0);
        }

        Assert.True(first.Token.IsCancellationRequested);
        first.Complete();
        Assert.Single(_loader.Calls);

        _ui.Timers[0].Tick();
        (await _loader.NextCallAsync()).Complete();
        await _ui.WaitForObservedAsync();

        Assert.Equal(["file0.cs", "file39.cs"], _loader.Calls.Select(call => call.Path));
    }

    [Fact]
    public async Task NewerDiff_CancelsTheOldOne_AndWaitsForTheOneWorker()
    {
        var old = Attach("old.cs");
        old.Show(0, 0);
        _ui.Timers[0].Tick();
        var first = await _loader.NextCallAsync();

        // The view shows the new diff in place of the old one.
        var newer = Attach("new.cs");
        var invokes = _ui.ResultInvokes;
        old.Hide();
        newer.Show(0, 0);
        Assert.True(first.Token.IsCancellationRequested);
        _ui.Timers[0].Tick();

        // The first load is still in its parse. One worker: the second one waits. A run that has the worker
        // asks the UI thread for its file before the call above returns.
        Assert.Equal(invokes, _ui.ResultInvokes);
        Assert.Single(_loader.Calls);

        first.Complete();
        var second = await _loader.NextCallAsync();
        Assert.Equal("new.cs", second.Path);
        second.Complete();
        await _ui.WaitForObservedAsync();

        Assert.Null(old.ColorsOf(0));
        Assert.NotNull(newer.ColorsOf(0));
    }

    [Fact]
    public async Task TwoDiffsOnScreen_BothGetColors_TheNewestFirst()
    {
        var first = Attach("first.cs");
        first.Show(0, 0);
        var cancelled = await _loader.NextCallAsync();

        var second = Attach("second.cs");
        second.Show(0, 0);
        // Each render shows both again. It must not turn their order around.
        first.Show(0, 0);
        second.Show(0, 0);
        Assert.True(cancelled.Token.IsCancellationRequested);
        _ui.Timers[0].Tick();
        cancelled.Complete();
        var newest = await _loader.NextCallAsync();
        newest.Complete();
        await _ui.WaitForObservedAsync();

        // The older one is not started at once: the newest can be about to replace it.
        Assert.Equal(2, _loader.Calls.Count);
        _ui.Timers[0].Tick();
        var older = await _loader.NextCallAsync();
        older.Complete();
        await _ui.WaitForObservedAsync();

        Assert.Equal(("second.cs", "first.cs"), (newest.Path, older.Path));
        Assert.NotNull(first.ColorsOf(0));
        Assert.NotNull(second.ColorsOf(0));
    }

    [Fact]
    public async Task HiddenNewestDiff_GivesItsPlaceToTheOtherDiffOnScreen()
    {
        var first = Attach("first.cs");
        first.Show(0, 0);
        var replaced = await _loader.NextCallAsync();
        var second = Attach("second.cs");
        second.Show(0, 0);
        _ui.Timers[0].Tick();
        replaced.Complete();
        var cancelled = await _loader.NextCallAsync();

        second.Hide();
        Assert.True(cancelled.Token.IsCancellationRequested);
        _ui.Timers[0].Tick();
        cancelled.Complete();
        var other = await _loader.NextCallAsync();
        other.Complete();
        await _ui.WaitForObservedAsync();

        Assert.Equal("first.cs", other.Path);
        Assert.NotNull(first.ColorsOf(0));
        Assert.Null(second.ColorsOf(0));
    }

    [Fact]
    public async Task WaitForColors_EndsWhenTheyAreLoaded_WithNoDeadline()
    {
        var lines = Lines("a.cs");

        var wait = _service.WaitForColorsAsync(lines, NoDeadline, TestContext.Current.CancellationToken);
        (await _loader.NextCallAsync()).Complete();
        await wait;

        Assert.NotNull(((SyntaxDiffLines)lines).Syntax.ColorsOf(0));
    }

    [Fact]
    public async Task WaitForColors_EndsAtTheDeadline_AndTheColorsComeLater()
    {
        var lines = Lines("a.cs");
        var diff = ((SyntaxDiffLines)lines).Syntax;

        var deadline = new TaskCompletionSource();
        var wait = _service.WaitForColorsAsync(lines, deadline.Task, TestContext.Current.CancellationToken);
        var call = await _loader.NextCallAsync();
        Assert.False(wait.IsCompleted);
        deadline.SetResult();
        await wait;

        // A view has the diff now, and its render does not start the load again.
        var changes = 0;
        diff.Changed += () => changes++;
        diff.Show(0, 0);
        Assert.False(call.Token.IsCancellationRequested);
        call.Complete();
        await _ui.WaitForObservedAsync();

        Assert.Equal((1, 1), (changes, _loader.Calls.Count));
    }

    [Fact]
    public async Task CancelledWait_CancelsTheLoad()
    {
        using var cancellation = new CancellationTokenSource();
        var wait = _service.WaitForColorsAsync(Lines("a.cs"), NoDeadline, cancellation.Token);
        var call = await _loader.NextCallAsync();

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
        Assert.True(call.Token.IsCancellationRequested);
        Assert.True(_service.IsIdle);
        call.Complete();
        await _ui.WaitForObservedAsync();
    }

    // A diff with no source gets no colors, as with highlighting off.
    [Fact]
    public async Task WaitForColors_OfLinesWithoutColors_EndsAtOnce()
    {
        var wait = _service.WaitForColorsAsync([new DiffLine(DiffLineKind.Added, null, 1, "x")], NoDeadline, TestContext.Current.CancellationToken);

        Assert.True(wait.IsCompletedSuccessfully);
        await wait;
        Assert.Empty(_ui.Timers);
    }

    // The limit of the click has ended.
    [Fact]
    public void WaitForColors_AfterTheDeadline_DoesNotWait_AndStartsNothing()
    {
        var wait = _service.WaitForColorsAsync(Lines("a.cs"), Task.CompletedTask, TestContext.Current.CancellationToken);

        Assert.True(wait.IsCompletedSuccessfully);
        Assert.Empty(_loader.Calls);
    }

    [Fact]
    public async Task WaitForColors_SoonAfterAnotherDiff_DoesNotWait()
    {
        Attach("a.cs").Show(0, 0);
        await _loader.NextCallAsync();

        var wait = _service.WaitForColorsAsync(Lines("b.cs"), NoDeadline, TestContext.Current.CancellationToken);

        Assert.True(wait.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task Hide_CancelsTheWork_AndShowStartsItAgain()
    {
        var diff = Attach("a.cs");
        diff.Show(0, 0);
        _ui.Timers[0].Tick();
        var first = await _loader.NextCallAsync();

        diff.Hide();
        Assert.True(first.Token.IsCancellationRequested);
        first.Complete();
        await _ui.WaitForObservedAsync();
        Assert.Null(diff.ColorsOf(0));

        diff.Show(0, 0);
        _ui.Timers[0].Tick();
        (await _loader.NextCallAsync()).Complete();
        await _ui.WaitForObservedAsync();
        Assert.NotNull(diff.ColorsOf(0));
    }

    [Fact]
    public async Task SeveralFiles_LoadOnlyTheVisibleOnes()
    {
        var diff = AttachFiles("a.cs", "b.cs", "c.cs");

        diff.Show(0, 0);
        _ui.Timers[0].Tick();
        (await _loader.NextCallAsync()).Complete();
        await _ui.WaitForObservedAsync();
        Assert.Equal(["a.cs"], _loader.Calls.Select(call => call.Path));

        diff.Show(0, 1);
        _ui.Timers[0].Tick();
        (await _loader.NextCallAsync()).Complete();
        await _ui.WaitForObservedAsync();

        Assert.Equal(["a.cs", "b.cs"], _loader.Calls.Select(call => call.Path));
        Assert.Null(diff.ColorsOf(2));
    }

    [Fact]
    public async Task EachFile_AsksForTheLastLineThatTheDiffShows()
    {
        var diff = AttachFiles("a.cs", "b.cs");

        diff.Show(0, 1);
        _ui.Timers[0].Tick();
        var first = await _loader.NextCallAsync();
        first.Complete();
        var second = await _loader.NextCallAsync();
        second.Complete();
        await _ui.WaitForObservedAsync();

        Assert.Equal((11, 12), (first.OldLines, first.NewLines));
        Assert.Equal((21, 22), (second.OldLines, second.NewLines));
    }

    [Fact]
    public async Task FailedLoad_LeavesTheDiffPlain_AndDoesNotRetry()
    {
        var diff = Attach("a.cs");
        diff.Show(0, 0);
        _ui.Timers[0].Tick();
        (await _loader.NextCallAsync()).Result.SetException(new IOException("locked"));
        await _ui.WaitForObservedAsync();

        diff.Show(0, 0);

        Assert.Null(diff.ColorsOf(0));
        Assert.False(_ui.Timers[0].IsEnabled);
        Assert.Contains("locked", Assert.Single(_warnings));
    }

    [Fact]
    public async Task ErrorAfterCancel_IsNotReported()
    {
        var diff = Attach("a.cs");
        diff.Show(0, 0);
        _ui.Timers[0].Tick();
        var call = await _loader.NextCallAsync();

        diff.Hide();
        call.Result.SetException(new InvalidOperationException("git was killed"));

        // An error that leaves the work fails this wait, and the app would log it as critical.
        await _ui.WaitForObservedAsync();
        Assert.Empty(_warnings);
    }

    [Fact]
    public async Task ColorsOverTheLimit_DropTheFilesFarFromTheScreen_WhichLoadAgain()
    {
        // Room for the colors of two files.
        var diff = AttachFiles(Service(maxBytesPerDiff: 2_000), "a.cs", "b.cs", "c.cs");

        await ShowAndLoadAsync(diff, 0, 0);
        await ShowAndLoadAsync(diff, 1, 1);
        await ShowAndLoadAsync(diff, 2, 2);

        Assert.Null(diff.ColorsOf(0));
        Assert.NotNull(diff.ColorsOf(1));
        Assert.NotNull(diff.ColorsOf(2));

        await ShowAndLoadAsync(diff, 0, 0);

        Assert.NotNull(diff.ColorsOf(0));
        Assert.Null(diff.ColorsOf(2));
        Assert.Equal(["a.cs", "b.cs", "c.cs", "a.cs"], _loader.Calls.Select(call => call.Path));
    }

    [Fact]
    public async Task FilesOnScreenOverTheLimit_AreKept_AndNothingLoadsAgain()
    {
        var diff = AttachFiles(Service(maxBytesPerDiff: 100), "a.cs", "b.cs", "c.cs");

        diff.Show(0, 2);
        _ui.Timers[0].Tick();
        for (var file = 0; file < 3; file++)
        {
            (await _loader.NextCallAsync()).Complete(lines: 100);
        }

        await _ui.WaitForObservedAsync();
        diff.Show(0, 2);

        Assert.False(_ui.Timers[0].IsEnabled);
        Assert.Equal(3, _loader.Calls.Count);
        Assert.All([0, 1, 2], file => Assert.NotNull(diff.ColorsOf(file)));
    }

    [Fact]
    public async Task TurnedOff_LoadsNothing_AndDropsTheColors_UntilItIsOnAgain()
    {
        var diff = Attach("a.cs");
        var changes = 0;
        diff.SettingsChanged += () => changes++;
        await ShowAndLoadAsync(diff, 0, 0);
        var off = SyntaxPreferences.Default with { Enabled = false };

        _service.Use(off);
        diff.Show(0, 0);

        Assert.Null(diff.ColorsOf(0));
        Assert.False(_ui.Timers[0].IsEnabled);
        Assert.Single(_loader.Calls);

        _service.Use(off with { Enabled = true });
        await ShowAndLoadAsync(diff, 0, 0);

        Assert.NotNull(diff.ColorsOf(0));
        Assert.Equal(2, changes);
    }

    [Fact]
    public async Task TurnedOff_DuringALoad_CancelsIt()
    {
        var diff = Attach("a.cs");
        diff.Show(0, 0);
        _ui.Timers[0].Tick();
        var call = await _loader.NextCallAsync();

        _service.Use(SyntaxPreferences.Default with { Enabled = false });
        Assert.True(call.Token.IsCancellationRequested);
        call.Complete();
        await _ui.WaitForObservedAsync();

        Assert.Null(diff.ColorsOf(0));
        Assert.True(_service.IsIdle);
    }

    [Fact]
    public async Task ANewSizeLimit_LoadsTheFileAgain_ButANewThemeDoesNot()
    {
        _service.Use(SyntaxPreferences.Default);
        var diff = Attach("a.cs");
        await ShowAndLoadAsync(diff, 0, 0);

        _service.Use(SyntaxPreferences.Default with { DarkTheme = "Dracula" });
        diff.Show(0, 0);
        Assert.False(_ui.Timers[0].IsEnabled);
        Assert.NotNull(diff.ColorsOf(0));

        _service.Use(SyntaxPreferences.Default with { MaxFileMegabytes = 3 });

        Assert.Equal(3 * 1024 * 1024, _loader.MaxFileBytes);
        Assert.Null(diff.ColorsOf(0));
        await ShowAndLoadAsync(diff, 0, 0);
        Assert.Equal(2, _loader.Calls.Count);
    }

    [Fact]
    public void Attach_WithNoSource_ReturnsTheSameLines()
    {
        IReadOnlyList<DiffLine> lines = [new DiffLine(DiffLineKind.Message, null, null, "Binary file")];

        Assert.Same(lines, _service.Attach(Repository, lines, [null]));
    }

    [Fact]
    public async Task WaitForColors_WithHighlightingOff_DoesNotWait()
    {
        _service.Use(SyntaxPreferences.Default with { Enabled = false });

        var wait = _service.WaitForColorsAsync(Lines("a.cs"), NoDeadline, TestContext.Current.CancellationToken);

        Assert.True(wait.IsCompletedSuccessfully);
        Assert.Empty(_ui.Timers);
        Assert.Empty(_loader.Calls);
    }

    [Fact]
    public async Task WaitForColors_OfALargeFile_EndsAtOnce_AndTheLoadGoesOn()
    {
        var lines = Lines("a.cs");
        var wait = _service.WaitForColorsAsync(lines, NoDeadline, TestContext.Current.CancellationToken);
        var call = await _loader.NextCallAsync();

        call.LargeFile!();
        await wait;

        Assert.False(call.Token.IsCancellationRequested);
        call.Complete();
        await _ui.WaitForObservedAsync();
        Assert.NotNull(((SyntaxDiffLines)lines).Syntax.ColorsOf(0));
    }

    [Fact]
    public async Task TurnedOff_EndsTheWait_AndClearsTheCacheAfterTheRunningLoad()
    {
        var wait = _service.WaitForColorsAsync(Lines("a.cs"), NoDeadline, TestContext.Current.CancellationToken);
        var call = await _loader.NextCallAsync();

        _service.Use(SyntaxPreferences.Default with { Enabled = false });
        await wait;

        // The load can still add its result.
        Assert.Equal(0, _loader.CacheClears);
        call.Complete();
        await _ui.WaitForObservedAsync();
        Assert.Equal(1, _loader.CacheClears);
    }

    private static Task NoDeadline { get; } = new TaskCompletionSource().Task;

    private IReadOnlyList<DiffLine> Lines(string path) =>
        _service.Attach(Repository, [new DiffLine(DiffLineKind.Added, null, 1, "x")], [Source(path)]);

    // The fake loader runs no git command.
    private static SyntaxRepository Repository { get; } = new(".", Runner: null!);

    private static SyntaxFileSource Source(string path) => new(Old: null, new SyntaxSide(path, "id", DiskPath: null));

    private DiffSyntax Attach(string path) => ((SyntaxDiffLines)Lines(path)).Syntax;

    private SyntaxService Service(long maxBytesPerDiff) => new(_ui, _loader, _warnings.Add, maxBytesPerDiff);

    private async Task ShowAndLoadAsync(DiffSyntax diff, int first, int last)
    {
        diff.Show(first, last);
        _ui.Timers[0].Tick();
        (await _loader.NextCallAsync()).Complete(lines: 100);
        await _ui.WaitForObservedAsync();
    }

    private DiffSyntax AttachFiles(params string[] paths) => AttachFiles(_service, paths);

    private DiffSyntax AttachFiles(SyntaxService service, params string[] paths)
    {
        var lines = new List<DiffLine>();
        for (var file = 0; file < paths.Length; file++)
        {
            var at = (file * 10) + 10;
            lines.Add(new DiffLine(DiffLineKind.FileHeader, null, null, paths[file]));
            lines.Add(new DiffLine(DiffLineKind.Removed, at + 1, null, "old"));
            lines.Add(new DiffLine(DiffLineKind.Added, null, at + 2, "new"));
        }

        return ((SyntaxDiffLines)service.Attach(Repository, lines, paths.Select(Source).ToArray())).Syntax;
    }

    private sealed class FakeLoader : ISyntaxLoader
    {
        private readonly List<Call> _calls = [];
        private int _taken;

        public SemaphoreSlim Started { get; } = new(0);

        public int MaxFileBytes { get; set; }

        public int CacheClears { get; private set; }

        public void ClearCache() => CacheClears++;

        public SyntaxColorScheme Scheme { get; } = new(new TextMateThemes(_ => { }));

        public IReadOnlyList<Call> Calls
        {
            get
            {
                lock (_calls)
                {
                    return _calls.ToList();
                }
            }
        }

        // It does not end on cancel by itself, like a parse that is in the middle of a line.
        public async Task<SyntaxFileColors> LoadAsync(
            SyntaxRepository repository,
            SyntaxFileSource source,
            int oldLines,
            int newLines,
            Action? onLargeFile = null,
            CancellationToken cancellationToken = default)
        {
            var call = new Call(source.New!.Path, oldLines, newLines, cancellationToken) { LargeFile = onLargeFile };
            lock (_calls)
            {
                _calls.Add(call);
            }

            Started.Release();
            return await call.Result.Task;
        }

        public async Task<Call> NextCallAsync()
        {
            Assert.True(await Started.WaitAsync(TimeSpan.FromSeconds(30)), "The loader was not called.");
            return Calls[_taken++];
        }
    }

    private sealed record Call(string Path, int OldLines, int NewLines, CancellationToken Token)
    {
        public TaskCompletionSource<SyntaxFileColors> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Action? LargeFile { get; init; }

        // Each line adds 8 bytes to the estimate of the result.
        public void Complete(int lines = 1) => Result.SetResult(new SyntaxFileColors(
            Old: null,
            new SyntaxSideColors(Enumerable.Repeat("x", lines).ToArray(), HighlightedFile.Plain)));
    }
}
