using Woodpile.App.Highlighting;
using Woodpile.App.Highlighting.TextMate;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class RepoBrowserContentsSyntaxTests
{
    [Fact]
    public async Task FileText_AppearsBeforeColors_AndColorsFollowForTheSameBlob()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.cs", "int a = 1;\nint b = 2;\n");
        repo.Commit("First");
        var deps = new Dependencies();
        await using var browser = await OpenAsync(repo, deps);
        var model = browser.Model;
        await SelectAsync(model, "a.cs");
        Assert.True(model.HasContentsLines);
        Assert.Null(model.ContentsSyntax);

        var call = await deps.Loader.NextCallAsync();
        Assert.Equal(("a.cs", model.SelectedRow!.Oid, 2), (call.Path, call.Oid, call.Lines));
        Assert.False(call.Token.IsCancellationRequested);
        var colors = call.Complete(2);
        await WaitUntilAsync(() => model.ContentsSyntax is not null);

        Assert.Same(colors, model.ContentsSyntax!.Colors);
        Assert.Equal(["int a = 1;", "int b = 2;"], model.ContentsLines);
    }

    [Fact]
    public async Task FileSwitch_CancelsOldColors_AndLateResultIsIgnored()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.cs", "int a = 1;\n");
        repo.WriteFile("b.cs", "int b = 2;\n");
        repo.Commit("First");
        var deps = new Dependencies();
        await using var browser = await OpenAsync(repo, deps);
        var model = browser.Model;

        await SelectAsync(model, "a.cs");
        var oldCall = await deps.Loader.NextCallAsync();
        await SelectAsync(model, "b.cs");
        Assert.True(oldCall.Token.IsCancellationRequested);
        oldCall.Complete(1);
        var newCall = await deps.Loader.NextCallAsync();
        var colors = newCall.Complete(1);
        await WaitUntilAsync(() => model.ContentsSyntax is not null);
        var shown = model.ContentsSyntax;
        await deps.Ui.WaitForObservedAsync();
        Assert.Same(shown, model.ContentsSyntax);
        Assert.Same(colors, shown!.Colors);
    }

    [Fact]
    public async Task RefChange_CancelsOldColors_AndLateResultIsIgnored()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.cs", "int old = 1;\n");
        repo.Commit("First");
        repo.Branch("old");
        repo.WriteFile("a.cs", "int now = 1;\n");
        repo.Commit("Second");
        var deps = new Dependencies();
        await using var browser = await OpenAsync(repo, deps);
        var model = browser.Model;
        await SelectAsync(model, "a.cs");
        var oldCall = await deps.Loader.NextCallAsync();

        Assert.True(await model.SelectInputAsync("refs/heads/old"));
        await WaitUntilAsync(() => model.Reference == "refs/heads/old" && !model.IsContentsLoading && model.HasContentsLines);
        Assert.True(oldCall.Token.IsCancellationRequested);
        Assert.Equal(["int old = 1;"], model.ContentsLines);
        oldCall.Complete(1);
        var newCall = await deps.Loader.NextCallAsync();
        var colors = newCall.Complete(1);
        await WaitUntilAsync(() => model.ContentsSyntax is not null);
        await deps.Ui.WaitForObservedAsync();
        Assert.Same(colors, model.ContentsSyntax!.Colors);
    }

    [Fact]
    public async Task ModeAndFolderAndClose_CancelColors_AndClearTheSyntax()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.cs", "int a = 1;\n");
        repo.WriteFile("folder/b.cs", "int b = 2;\n");
        repo.Commit("First");
        var deps = new Dependencies();
        await using var browser = await OpenAsync(repo, deps);
        var model = browser.Model;

        await SelectAsync(model, "a.cs");
        var first = await deps.Loader.NextCallAsync();
        first.Complete(1);
        await WaitUntilAsync(() => model.ContentsSyntax is not null);

        model.DetailMode = BrowserDetailMode.History;
        Assert.True(first.Token.IsCancellationRequested || model.ContentsSyntax is null);
        Assert.Null(model.ContentsSyntax);

        model.DetailMode = BrowserDetailMode.Contents;
        await WaitUntilAsync(() => !model.IsContentsLoading && model.HasContentsLines);
        var second = await deps.Loader.NextCallAsync();
        Assert.False(second.Token.IsCancellationRequested);

        var folder = model.Rows.Cast<RepoTreeRow>().Single(row => row.Name == "folder");
        model.SelectedRow = folder;
        await WaitUntilAsync(() => !model.IsContentsLoading && model.HasContentsEntries);
        Assert.True(second.Token.IsCancellationRequested);
        Assert.Null(model.ContentsSyntax);
        second.Complete(1);
        await deps.Ui.WaitForObservedAsync();
        Assert.Null(model.ContentsSyntax);

        var a = model.Rows.Cast<RepoTreeRow>().Single(row => row.Name == "a.cs");
        model.SelectedRow = a;
        await WaitUntilAsync(() => !model.IsContentsLoading && model.HasContentsLines);
        var third = await deps.Loader.NextCallAsync();
        model.Dispose();
        Assert.True(third.Token.IsCancellationRequested);
        Assert.Null(model.ContentsSyntax);
        Assert.False(browser.Host.HasSubscribers);
        third.Complete(1);
        await deps.Ui.WaitForObservedAsync();
    }

    [Fact]
    public async Task Settings_ThemeRedrawsWithoutRead_DisableClears_EnableAndLimitReload()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.cs", "int a = 1;\n");
        repo.Commit("First");
        var deps = new Dependencies();
        await using var browser = await OpenAsync(repo, deps);
        var model = browser.Model;
        await SelectAsync(model, "a.cs");
        var firstCall = await deps.Loader.NextCallAsync();
        var firstColors = firstCall.Complete(1);
        await WaitUntilAsync(() => model.ContentsSyntax is not null);
        var firstSyntax = model.ContentsSyntax!;

        deps.Service.Use(SyntaxPreferences.Default with { DarkTheme = "Dracula" });
        Assert.Single(deps.Loader.Calls);
        Assert.NotSame(firstSyntax, model.ContentsSyntax);
        Assert.Same(firstColors, model.ContentsSyntax!.Colors);
        Assert.False(firstCall.Token.IsCancellationRequested);

        deps.Service.Use(SyntaxPreferences.Default with { Enabled = false });
        Assert.Null(model.ContentsSyntax);
        Assert.Single(deps.Loader.Calls);
        Assert.Equal(["int a = 1;"], model.ContentsLines);

        deps.Service.Use(SyntaxPreferences.Default with { Enabled = true, DarkTheme = "Dracula" });
        var secondCall = await deps.Loader.NextCallAsync();
        var secondColors = secondCall.Complete(1);
        await WaitUntilAsync(() => model.ContentsSyntax is not null);
        Assert.Same(secondColors, model.ContentsSyntax!.Colors);

        deps.Service.Use(SyntaxPreferences.Default with { Enabled = true, DarkTheme = "Dracula", MaxFileMegabytes = 3 });
        await WaitUntilAsync(() => model.ContentsSyntax is null);
        var thirdCall = await deps.Loader.NextCallAsync();
        Assert.Equal(3 * 1024 * 1024, deps.Loader.MaxFileBytes);
        var thirdColors = thirdCall.Complete(1);
        await WaitUntilAsync(() => model.ContentsSyntax is not null);
        Assert.Same(thirdColors, model.ContentsSyntax!.Colors);
        Assert.Equal(3, deps.Loader.Calls.Count);
    }

    [Fact]
    public async Task Settings_DisabledDuringALoad_CancelsItAndStaysPlain()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.cs", "int a = 1;\n");
        repo.Commit("First");
        var deps = new Dependencies();
        await using var browser = await OpenAsync(repo, deps);
        var model = browser.Model;
        await SelectAsync(model, "a.cs");
        var call = await deps.Loader.NextCallAsync();

        deps.Service.Use(SyntaxPreferences.Default with { Enabled = false });
        Assert.True(call.Token.IsCancellationRequested);
        call.Complete(1);
        await deps.Ui.WaitForObservedAsync();
        Assert.Null(model.ContentsSyntax);
        Assert.Equal(["int a = 1;"], model.ContentsLines);
        Assert.Single(deps.Loader.Calls);
    }

    [Fact]
    public async Task SyntaxFailure_LeavesPlainText_Warns_AndKeepsContents()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.cs", "int a = 1;\n");
        repo.Commit("First");
        var deps = new Dependencies();
        await using var browser = await OpenAsync(repo, deps);
        var model = browser.Model;
        await SelectAsync(model, "a.cs");
        var call = await deps.Loader.NextCallAsync();

        call.Fail(new IOException("locked"));

        await deps.Ui.WaitForObservedAsync();
        Assert.Null(model.ContentsSyntax);
        Assert.Equal(["int a = 1;"], model.ContentsLines);
        Assert.Equal(string.Empty, model.ContentsMessage);
        Assert.Contains("locked", Assert.Single(deps.Warnings));
    }

    [Fact]
    public async Task BinaryAndEmptyFiles_RequestNoColors()
    {
        using var repo = new TempRepo();
        repo.WriteFile("empty.cs", string.Empty);
        File.WriteAllBytes(Path.Combine(repo.RepoPath, "bin.cs"), [1, 0, 2]);
        repo.Commit("First");
        var deps = new Dependencies();
        await using var browser = await OpenAsync(repo, deps);
        var model = browser.Model;

        await SelectRowAsync(model, "empty.cs");
        Assert.Equal("The file is empty.", model.ContentsMessage);
        await SelectRowAsync(model, "bin.cs");
        Assert.Equal("Binary file", model.ContentsMessage);
        Assert.Empty(deps.Loader.Calls);
        Assert.Null(model.ContentsSyntax);
    }

    private static async Task SelectRowAsync(RepoBrowserViewModel model, string path)
    {
        var row = model.Rows.Cast<RepoTreeRow>().Single(entry => entry.Path == path);
        model.SelectedRow = row;
        await WaitUntilAsync(() => !model.IsContentsLoading);
    }

    private static async Task SelectAsync(RepoBrowserViewModel model, string path)
    {
        var row = model.Rows.Cast<RepoTreeRow>().Single(entry => entry.Path == path);
        model.SelectedRow = row;
        await WaitUntilAsync(() => !model.IsContentsLoading && model.HasContentsLines);
    }

    private static async Task<Browser> OpenAsync(TempRepo repo, Dependencies dependencies)
    {
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var host = new Host();
        var model = new RepoBrowserViewModel(
            session, new RepoTreeCache(), host, "harbor", BrowserReference.FromInitialReference("main"),
            dependencies: dependencies.Create());
        await model.InitializeAsync();
        await WaitUntilAsync(() => !model.IsContentsLoading);
        return new Browser(model, host);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        Assert.True(condition(), "The condition was not true before the timeout.");
    }

    private sealed class Dependencies
    {
        public InlineUiDispatcher Ui { get; } = new();

        public List<string> Warnings { get; } = [];

        public TestLoader Loader { get; } = new();

        public SyntaxService Service { get; }

        public Dependencies()
        {
            Service = new SyntaxService(Ui, Loader, Warnings.Add);
            Service.Use(SyntaxPreferences.Default);
        }

        public RepoBrowserDependencies Create() =>
            new(Ui, Service, new DiffDisplayViewModel(), () => Task.CompletedTask);
    }

    private sealed class Browser(RepoBrowserViewModel model, Host host) : IAsyncDisposable
    {
        public RepoBrowserViewModel Model { get; } = model;

        public Host Host { get; } = host;

        public ValueTask DisposeAsync()
        {
            Model.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class Host : IRepoBrowserHost
    {
        public event Action? RefsChanged;

        public event Action? Closed;

        public bool HasSubscribers => RefsChanged is not null || Closed is not null;
    }

    private sealed class TestLoader : ISyntaxLoader
    {
        private readonly List<Call> _calls = [];
        private int _taken;

        public SemaphoreSlim Started { get; } = new(0);

        public int MaxFileBytes { get; set; }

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

        public void ClearCache()
        {
        }

        public async Task<SyntaxFileColors> LoadAsync(
            SyntaxRepository repository,
            SyntaxFileSource source,
            int oldLines,
            int newLines,
            Action? onLargeFile = null,
            CancellationToken cancellationToken = default)
        {
            var call = new Call(source.New!.Path, source.New.BlobId!, oldLines, newLines, cancellationToken);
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

    private sealed record Call(string Path, string Oid, int OldLines, int Lines, CancellationToken Token)
    {
        public TaskCompletionSource<SyntaxFileColors> Result { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public SyntaxSideColors Complete(int lines)
        {
            var colors = new SyntaxSideColors(Enumerable.Repeat("x", lines).ToArray(), HighlightedFile.Plain);
            Result.SetResult(new SyntaxFileColors(Old: null, colors));
            return colors;
        }

        public void Fail(Exception exception) => Result.SetException(exception);
    }
}
