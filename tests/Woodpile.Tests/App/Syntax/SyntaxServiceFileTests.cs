using Woodpile.App.Highlighting;
using Woodpile.App.Highlighting.TextMate;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Tests.App.Fakes;

namespace Woodpile.Tests.App.Syntax;

public sealed class SyntaxServiceFileTests
{
    private readonly InlineUiDispatcher _ui = new();
    private readonly FakeLoader _loader = new();
    private readonly List<string> _warnings = [];
    private readonly SyntaxService _service;

    public SyntaxServiceFileTests() => _service = new SyntaxService(_ui, _loader, _warnings.Add);

    [Fact]
    public async Task LoadBlob_ReturnsColorsOfTheNewSide()
    {
        var load = _service.LoadBlobAsync(Repository, "a.cs", "oid1", 12, TestContext.Current.CancellationToken);

        var call = await _loader.NextCallAsync();
        Assert.Equal(("a.cs", 0, 12), (call.Path, call.OldLines, call.NewLines));
        call.Complete(lines: 12);

        var colors = await load;
        Assert.NotNull(colors);
        Assert.Single(_loader.Calls);
    }

    [Fact]
    public async Task LoadBlob_WithHighlightingOff_ReadsNothing()
    {
        _service.Use(SyntaxPreferences.Default with { Enabled = false });

        var colors = await _service.LoadBlobAsync(Repository, "a.cs", "oid1", 12, TestContext.Current.CancellationToken);

        Assert.Null(colors);
        Assert.Empty(_loader.Calls);
    }

    [Fact]
    public async Task LoadBlob_RejectsMissingInputWithoutARead()
    {
        Assert.Null(await _service.LoadBlobAsync(Repository, "", "oid1", 12, TestContext.Current.CancellationToken));
        Assert.Null(await _service.LoadBlobAsync(Repository, "a.cs", "", 12, TestContext.Current.CancellationToken));
        Assert.Null(await _service.LoadBlobAsync(Repository, "a.cs", "oid1", 0, TestContext.Current.CancellationToken));
        Assert.Empty(_loader.Calls);
    }

    [Fact]
    public async Task LoadBlob_TurnedOffDuringALoad_CancelsItAndReturnsNothing()
    {
        var load = _service.LoadBlobAsync(Repository, "a.cs", "oid1", 12, TestContext.Current.CancellationToken);
        var call = await _loader.NextCallAsync();

        _service.Use(SyntaxPreferences.Default with { Enabled = false });
        Assert.True(call.Token.IsCancellationRequested);
        call.Complete();
        Assert.Null(await load);
        await _ui.WaitForObservedAsync();
        Assert.Equal(1, _loader.CacheClears);
    }

    [Fact]
    public async Task LoadBlob_NewSizeLimit_CancelsTheOldLoadAndDoesNotPublishIt()
    {
        _service.Use(SyntaxPreferences.Default);
        var oldLoad = _service.LoadBlobAsync(Repository, "a.cs", "old", 12, TestContext.Current.CancellationToken);
        var oldCall = await _loader.NextCallAsync();

        _service.Use(SyntaxPreferences.Default with { MaxFileMegabytes = 3 });
        Assert.True(oldCall.Token.IsCancellationRequested);
        oldCall.Complete();
        Assert.Null(await oldLoad);

        var newLoad = _service.LoadBlobAsync(Repository, "a.cs", "new", 12, TestContext.Current.CancellationToken);
        var newCall = await _loader.NextCallAsync();
        newCall.Complete();
        Assert.NotNull(await newLoad);
        Assert.Equal(2, _loader.Calls.Count);
    }

    [Fact]
    public async Task LoadBlob_ThemeChange_DoesNotCancelOrReload()
    {
        _service.Use(SyntaxPreferences.Default);
        var changes = 0;
        _service.SettingsChanged += () => changes++;
        var load = _service.LoadBlobAsync(Repository, "a.cs", "oid1", 12, TestContext.Current.CancellationToken);
        var call = await _loader.NextCallAsync();

        _service.Use(SyntaxPreferences.Default with { DarkTheme = "Dracula" });

        Assert.False(call.Token.IsCancellationRequested);
        Assert.Equal(1, changes);
        call.Complete();
        Assert.NotNull(await load);
        Assert.Single(_loader.Calls);
    }

    [Fact]
    public async Task LoadBlob_Error_ReturnsNullAndWarns()
    {
        var load = _service.LoadBlobAsync(Repository, "a.cs", "oid1", 12, TestContext.Current.CancellationToken);
        var call = await _loader.NextCallAsync();

        call.Result.SetException(new IOException("locked"));

        Assert.Null(await load);
        Assert.Contains("locked", Assert.Single(_warnings));
    }

    [Fact]
    public async Task LoadBlob_CancelledByTheCaller_Throws()
    {
        using var cancellation = new CancellationTokenSource();
        var load = _service.LoadBlobAsync(Repository, "a.cs", "oid1", 12, cancellation.Token);
        var call = await _loader.NextCallAsync();

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => load);
        Assert.True(call.Token.IsCancellationRequested);
        call.Complete();
    }

    [Fact]
    public async Task LoadBlob_WaitsBehindADiffOnTheSameWorker()
    {
        var diff = Attach("a.cs");
        diff.Show(0, 0);
        _ui.Timers[0].Tick();
        var diffCall = await _loader.NextCallAsync();

        var fileLoad = _service.LoadBlobAsync(Repository, "b.cs", "oid2", 4, TestContext.Current.CancellationToken);
        Assert.Single(_loader.Calls);
        diffCall.Complete();
        await _ui.WaitForObservedAsync();

        var fileCall = await _loader.NextCallAsync();
        Assert.Equal("b.cs", fileCall.Path);
        fileCall.Complete(lines: 4);
        Assert.NotNull(await fileLoad);
        Assert.NotNull(diff.ColorsOf(0));
        Assert.Equal(2, _loader.Calls.Count);
    }

    [Fact]
    public async Task Diff_WaitsForAFileLoadOnTheSameWorker()
    {
        var fileLoad = _service.LoadBlobAsync(Repository, "a.cs", "oid1", 4, TestContext.Current.CancellationToken);
        var fileCall = await _loader.NextCallAsync();
        var diff = Attach("b.cs");
        var invokes = _ui.ResultInvokes;
        diff.Show(0, 0);
        _ui.Timers[0].Tick();

        // A run that has the worker asks the UI thread for its file before the call above returns.
        Assert.Equal(invokes, _ui.ResultInvokes);
        Assert.Single(_loader.Calls);

        fileCall.Complete(lines: 4);
        Assert.NotNull(await fileLoad);
        var diffCall = await _loader.NextCallAsync();
        Assert.Equal("b.cs", diffCall.Path);
        diffCall.Complete();
        await _ui.WaitForObservedAsync();
        Assert.NotNull(diff.ColorsOf(0));
        Assert.Equal(2, _loader.Calls.Count);
    }

    private static SyntaxRepository Repository { get; } = new(".", Runner: null!);

    private static SyntaxFileSource Source(string path) => new(Old: null, new SyntaxSide(path, "id", DiskPath: null));

    private DiffSyntax Attach(string path) =>
        ((SyntaxDiffLines)_service.Attach(
            Repository, [new DiffLine(DiffLineKind.Added, null, 1, "x")], [Source(path)])).Syntax;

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

        public async Task<SyntaxFileColors> LoadAsync(
            SyntaxRepository repository,
            SyntaxFileSource source,
            int oldLines,
            int newLines,
            Action? onLargeFile = null,
            CancellationToken cancellationToken = default)
        {
            var call = new Call(source.New!.Path, oldLines, newLines, cancellationToken);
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
        public TaskCompletionSource<SyntaxFileColors> Result { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Complete(int lines = 1) => Result.SetResult(new SyntaxFileColors(
            Old: null,
            new SyntaxSideColors(Enumerable.Repeat("x", lines).ToArray(), HighlightedFile.Plain)));
    }
}
