using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.App.Highlighting;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class RepoBrowserLastChangeTests
{
    [Fact]
    public async Task UnknownCapabilityDoesNotRequestMetadata()
    {
        using var repo = CreateRepo();
        using var model = await CreateAsync(repo, false, (_, _, _) => throw new InvalidOperationException());
        await WaitAsync(() => model.HasContentsEntries);
        Assert.False(model.ShowLastChangeColumn);
        Assert.All(model.ContentsEntries, row => Assert.False(row.ShowLastChange));
    }

    [Fact]
    public async Task FailureKeepsFolderContentsAndReportsUnavailable()
    {
        using var repo = CreateRepo();
        var errors = new List<Exception>();
        using var model = await CreateAsync(repo, true,
            (_, _, _) => Task.FromException<IReadOnlyDictionary<string, LastChange>>(
                new GitException("git", ["last-modified"], repo.RepoPath, 1, "unsupported")),
            exception => errors.Add(exception));
        await WaitAsync(() => model.HasContentsNotice);
        Assert.True(model.ShowLastChangeColumn);
        Assert.Equal(2, model.ContentsEntries.Count);
        Assert.Equal("Last change is unavailable for this folder.", model.ContentsNotice);
        Assert.Single(errors);
        Assert.All(model.ContentsEntries, row => Assert.Equal(string.Empty, row.LastChange));
    }

    [Fact]
    public async Task ChangingFolderCancelsOldMetadataAndCannotPublishStaleResult()
    {
        using var repo = CreateRepo();
        var old = new TaskCompletionSource<IReadOnlyDictionary<string, LastChange>>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken oldToken = default;
        var ui = new InlineUiDispatcher();
        using var model = await CreateAsync(repo, true, (_, path, token) =>
        {
            if (path.Length == 0)
            {
                oldToken = token;
                return old.Task;
            }

            IReadOnlyDictionary<string, LastChange> result = new Dictionary<string, LastChange>
            {
                ["folder/child.txt"] = new("id", new DateOnly(2026, 1, 2), "new subject"),
            };
            return Task.FromResult(result);
        }, ui: ui);
        await WaitAsync(() => oldToken.CanBeCanceled && model.HasContentsEntries);
        var oldRows = model.ContentsEntries.ToList();
        model.SelectedRow = model.Rows.Cast<RepoTreeRow>().Single(row => row.Path == "folder");
        await WaitAsync(() => model.ContentsEntries.Any(row => row.LastChange.Contains("new subject", StringComparison.Ordinal)));
        Assert.True(oldToken.IsCancellationRequested);
        Assert.All(oldRows, row =>
        {
            Assert.False(row.IsLastChangeLoading);
            Assert.Equal(string.Empty, row.LastChange);
        });
        old.SetResult(new Dictionary<string, LastChange>
        {
            ["folder"] = new("old", DateOnly.FromDateTime(DateTime.UtcNow), "old subject"),
        });
        await ui.WaitForObservedAsync();
        var row = Assert.Single(model.ContentsEntries);
        Assert.Contains("new subject", row.LastChange);
        Assert.DoesNotContain("old subject", row.LastChange);
        Assert.False(model.HasContentsNotice);
    }

    [Fact]
    public async Task MissingPathIsReportedWithoutChangingContents()
    {
        using var repo = CreateRepo();
        using var model = await CreateAsync(repo, true, (_, _, _) =>
            Task.FromResult<IReadOnlyDictionary<string, LastChange>>(new Dictionary<string, LastChange>()));
        await WaitAsync(() => model.HasContentsNotice);
        Assert.Equal(2, model.ContentsEntries.Count);
        Assert.Equal("Last change is unavailable for this folder.", model.ContentsNotice);
    }

    [Fact]
    public async Task ChangingReferenceCancelsPreviousMetadataAndIgnoresItsFailure()
    {
        using var repo = CreateRepo();
        repo.Branch("alternate");
        var old = new TaskCompletionSource<IReadOnlyDictionary<string, LastChange>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        CancellationToken oldToken = default;
        var ui = new InlineUiDispatcher();
        using var model = await CreateAsync(repo, true, (_, _, token) =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                oldToken = token;
                return old.Task;
            }

            var change = new LastChange("id", DateOnly.FromDateTime(DateTime.UtcNow), "fresh");
            return Task.FromResult<IReadOnlyDictionary<string, LastChange>>(new Dictionary<string, LastChange>
            {
                ["folder"] = change,
                ["root.txt"] = change,
            });
        }, ui: ui);
        await WaitAsync(() => oldToken.CanBeCanceled);
        await model.SelectReferenceAsync(BrowserReference.Named("refs/heads/alternate"));
        await WaitAsync(() => model.ContentsEntries.Count == 2 &&
            model.ContentsEntries.All(row => row.LastChange.StartsWith("fresh", StringComparison.Ordinal)));
        Assert.True(oldToken.IsCancellationRequested);
        old.SetException(new IOException("old error"));
        await ui.WaitForObservedAsync();
        Assert.False(model.HasContentsNotice);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RejectedReferenceKeepsPendingMetadataForPublishedFolder(bool rejectBeforeResolution)
    {
        using var repo = CreateRepo();
        var pending = new TaskCompletionSource<IReadOnlyDictionary<string, LastChange>>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken token = default;
        using var model = await CreateAsync(repo, true, (_, _, ct) =>
        {
            token = ct;
            return pending.Task;
        });
        await WaitAsync(() => token.CanBeCanceled && model.HasContentsEntries);
        Assert.All(model.ContentsEntries, row =>
        {
            Assert.True(row.IsLastChangeLoading);
            Assert.Equal("Loading…", row.LastChange);
        });
        if (rejectBeforeResolution)
        {
            Assert.False(await model.SelectInputAsync(string.Empty));
        }
        else
        {
            await model.SelectReferenceAsync(BrowserReference.Named("refs/heads/does-not-exist"));
        }

        Assert.False(token.IsCancellationRequested);
        var change = new LastChange("id", DateOnly.FromDateTime(DateTime.UtcNow), "published");
        pending.SetResult(new Dictionary<string, LastChange> { ["folder"] = change, ["root.txt"] = change });
        await WaitAsync(() => model.ContentsEntries.All(row => row.LastChange.StartsWith("published", StringComparison.Ordinal)));
        Assert.All(model.ContentsEntries, row =>
        {
            Assert.False(row.IsLastChangeLoading);
            Assert.StartsWith("published", row.LastChange, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("git: 'last-modified' is not a git command")]
    [InlineData("error: unknown option 'max-depth=1'")]
    public async Task UnsupportedVendorCommandIsNotRetriedInAnotherFolder(string error)
    {
        using var repo = CreateRepo();
        var calls = 0;
        using var model = await CreateAsync(repo, true, (_, _, _) =>
        {
            calls++;
            return Task.FromException<IReadOnlyDictionary<string, LastChange>>(
                new GitException("git", ["last-modified"], repo.RepoPath, 1, error));
        });
        await WaitAsync(() => model.HasContentsNotice);
        Assert.False(model.ShowLastChangeColumn);
        model.SelectedRow = model.Rows.Cast<RepoTreeRow>().Single(row => row.Path == "folder");
        await WaitAsync(() => model.ContentsEntries.Count == 1 && model.HasContentsNotice);
        Assert.False(model.ShowLastChangeColumn);
        Assert.Equal(1, calls);
    }

    [NeedsFact(MachineAbility.GitLastModified)]
    public async Task ShallowRepositoryNeverRequestsLastModified()
    {
        using var repo = CreateRepo();
        repo.WriteFile("later.txt", "later");
        repo.Commit("Later");
        var clone = Path.Combine(repo.RepoPath, "shallow-copy");
        var source = new Uri(repo.RepoPath + Path.DirectorySeparatorChar).AbsoluteUri;
        await repo.Runner.RunAsync(repo.RepoPath, ["clone", "--quiet", "--depth=1", "--", source, clone]);
        var boundary = (await repo.Runner.RunAsync(clone, ["rev-parse", "HEAD"])).StandardOutput.Trim();
        var raw = await repo.Runner.RunAsync(clone, ["last-modified", "-z", "--max-depth=1", boundary, "--", "."]);
        Assert.Equal(boundary, LastModifiedParser.Parse(raw.StandardOutput)["root.txt"]);
        var original = (await repo.Runner.RunAsync(repo.RepoPath, ["rev-parse", "HEAD~1"])).StandardOutput.Trim();
        Assert.NotEqual(original, boundary);
        var log = new MemoryCommandLog();
        var runner = new GitRunner(repo.Runner.ExecutablePath, log);
        var session = await RepoSession.OpenAsync(runner, clone);
        var ui = new InlineUiDispatcher();
        var syntax = new SyntaxService(ui, HighlightFixture.CreateLoader(_ => { }), _ => { });
        var dependencies = new RepoBrowserDependencies(ui, syntax, new DiffDisplayViewModel(), SupportsLastModified: true);
        using var model = new RepoBrowserViewModel(session, new RepoTreeCache(), new Host(), "test", "main", dependencies: dependencies);
        await model.InitializeAsync();
        await WaitAsync(() => model.HasContentsNotice);
        Assert.False(model.ShowLastChangeColumn);
        Assert.Contains(model.ContentsEntries, row => row.Name == "root.txt" && row.LastChange.Length == 0);
        model.SelectedRow = model.Rows.Cast<RepoTreeRow>().Single(row => row.Path == "folder");
        await WaitAsync(() => model.ContentsEntries.Count == 1 && model.HasContentsNotice);
        Assert.DoesNotContain(log.Entries, entry => entry.Arguments.Contains("last-modified"));
        Assert.Equal(2, log.Entries.Count(entry => entry.Arguments.Contains("--is-shallow-repository")));
    }

    [NeedsFact(MachineAbility.GitLastModified)]
    public async Task RepositoryBecomingShallowIsRecheckedBeforeNextFolder()
    {
        using var repo = CreateRepo();
        repo.WriteFile("later.txt", "later");
        repo.Commit("Later");
        var clone = Path.Combine(repo.RepoPath, "full-copy");
        var source = new Uri(repo.RepoPath + Path.DirectorySeparatorChar).AbsoluteUri;
        await repo.Runner.RunAsync(repo.RepoPath, ["clone", "--quiet", "--", source, clone]);
        var log = new MemoryCommandLog();
        var runner = new GitRunner(repo.Runner.ExecutablePath, log);
        var session = await RepoSession.OpenAsync(runner, clone);
        var ui = new InlineUiDispatcher();
        var syntax = new SyntaxService(ui, HighlightFixture.CreateLoader(_ => { }), _ => { });
        var dependencies = new RepoBrowserDependencies(ui, syntax, new DiffDisplayViewModel(), SupportsLastModified: true);
        using var model = new RepoBrowserViewModel(session, new RepoTreeCache(), new Host(), "test", "main", dependencies: dependencies);
        await model.InitializeAsync();
        await WaitAsync(() => model.ContentsEntries.Any(row => row.LastChange.Contains("Initial", StringComparison.Ordinal)));
        await repo.Runner.RunAsync(clone, ["fetch", "--quiet", "--depth=1", "origin"]);
        Assert.Equal("true", (await repo.Runner.RunAsync(clone, ["rev-parse", "--is-shallow-repository"])).StandardOutput.Trim());
        model.SelectedRow = model.Rows.Cast<RepoTreeRow>().Single(row => row.Path == "folder");
        await WaitAsync(() => model.ContentsEntries.Count == 1 && model.HasContentsNotice);
        Assert.False(model.ShowLastChangeColumn);
        Assert.Empty(model.ContentsEntries[0].LastChange);
        Assert.Single(log.Entries, entry => entry.Arguments.Contains("last-modified"));
        Assert.Equal(2, log.Entries.Count(entry => entry.Arguments.Contains("--is-shallow-repository")));
        await repo.Runner.RunAsync(clone, ["fetch", "--quiet", "--unshallow", "origin"]);
        model.SelectRoot();
        await WaitAsync(() => model.ShowLastChangeColumn &&
            model.ContentsEntries.Any(row => row.LastChange.Contains("Initial", StringComparison.Ordinal)));
        Assert.False(model.HasContentsNotice);
        Assert.Equal(3, log.Entries.Count(entry => entry.Arguments.Contains("--is-shallow-repository")));
    }

    [Fact]
    public async Task CloseCancelsPendingMetadata()
    {
        using var repo = CreateRepo();
        var pending = new TaskCompletionSource<IReadOnlyDictionary<string, LastChange>>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken token = default;
        var model = await CreateAsync(repo, true, (_, _, ct) =>
        {
            token = ct;
            return pending.Task;
        });
        await WaitAsync(() => token.CanBeCanceled);
        var rows = model.ContentsEntries.ToList();
        model.Dispose();
        Assert.True(token.IsCancellationRequested);
        Assert.All(rows, row =>
        {
            Assert.False(row.IsLastChangeLoading);
            Assert.Equal(string.Empty, row.LastChange);
        });
        pending.SetResult(new Dictionary<string, LastChange>());
    }

    [Fact]
    public async Task CancellingLastChange_KeepsLoadedSubjectWithTheLoadingText()
    {
        using var repo = CreateRepo();
        using var model = await CreateAsync(repo, true, (_, _, _) =>
        {
            var change = new LastChange("id", DateOnly.FromDateTime(DateTime.UtcNow), "Loading…");
            return Task.FromResult<IReadOnlyDictionary<string, LastChange>>(new Dictionary<string, LastChange>
            {
                ["folder"] = change,
                ["root.txt"] = change,
            });
        });
        await WaitAsync(() => model.ContentsEntries.Count == 2 && model.ContentsEntries.All(row => !row.IsLastChangeLoading));
        var oldRows = model.ContentsEntries.ToList();
        Assert.All(oldRows, row => Assert.StartsWith("Loading…", row.LastChange, StringComparison.Ordinal));

        model.SelectedRow = model.Rows.Cast<RepoTreeRow>().Single(row => row.Path == "folder");
        await WaitAsync(() => model.ContentsEntries.Any(row => row.Path == "folder/child.txt") &&
            model.ContentsEntries.All(row => !row.IsLastChangeLoading));

        Assert.All(oldRows, row => Assert.StartsWith("Loading…", row.LastChange, StringComparison.Ordinal));
    }

    private static TempRepo CreateRepo()
    {
        var repo = new TempRepo();
        repo.WriteFile("root.txt", "root");
        repo.WriteFile("folder/child.txt", "child");
        repo.Commit("Initial");
        return repo;
    }

    private static async Task<RepoBrowserViewModel> CreateAsync(
        TempRepo repo, bool supported,
        Func<string, string, CancellationToken, Task<IReadOnlyDictionary<string, LastChange>>> read,
        Action<Exception>? report = null,
        InlineUiDispatcher? ui = null)
    {
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        ui ??= new InlineUiDispatcher();
        var syntax = new SyntaxService(ui, HighlightFixture.CreateLoader(_ => { }), _ => { });
        var dependencies = new RepoBrowserDependencies(ui, syntax, new DiffDisplayViewModel(), SupportsLastModified: supported);
        var model = new RepoBrowserViewModel(session, new RepoTreeCache(), new Host(), "test", "main",
            (message, exception) => { report?.Invoke(exception); return message; }, dependencies: dependencies);
        model.LastChangeSource = read;
        await model.InitializeAsync();
        return model;
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!condition() && DateTime.UtcNow < until)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    private sealed class Host : IRepoBrowserHost
    {
        public event Action? RefsChanged { add { } remove { } }
        public event Action? Closed { add { } remove { } }
    }
}
