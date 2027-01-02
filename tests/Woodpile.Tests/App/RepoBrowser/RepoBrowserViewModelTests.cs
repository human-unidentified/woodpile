using System.Runtime.CompilerServices;
using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class RepoBrowserViewModelTests
{
    [Fact]
    public async Task HexBranchAndObjectPrefix_RequiresExplicitChoice()
    {
        using var repo = CreateRepo();
        var sha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var prefix = sha[..7];
        repo.Branch(prefix);
        const string uniqueName = "00000000000000000000";
        Assert.Empty(repo.Run("rev-parse", $"--disambiguate={uniqueName}").StandardOutput.Trim());
        repo.Branch(uniqueName);
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var host = new FakeHost
        {
            Refs =
            [
                new RefInfo("main", RefKind.LocalBranch, sha),
                new RefInfo(prefix, RefKind.LocalBranch, sha),
                new RefInfo(uniqueName, RefKind.LocalBranch, sha),
            ],
        };
        using var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), host, "repo", "main");
        await viewModel.InitializeAsync();
        var row = viewModel.Rows.Cast<RepoTreeRow>().Single(entry => entry.Name == "a.txt");
        viewModel.SelectedRow = row;
        var rows = viewModel.Rows.Cast<RepoTreeRow>().ToArray();

        Assert.False(await viewModel.SelectInputAsync(prefix));
        Assert.Contains("ambiguous", viewModel.Banner, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("full ref name", viewModel.Banner, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("full commit SHA", viewModel.Banner, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("refs/heads/main", viewModel.Reference);
        Assert.Equal(sha, viewModel.CommitSha);
        Assert.Same(row, viewModel.SelectedRow);
        Assert.Equal(rows, viewModel.Rows.Cast<RepoTreeRow>());
        Assert.False(await viewModel.SelectInputAsync($"{prefix}~0"));
        Assert.Equal("refs/heads/main", viewModel.Reference);
        Assert.Same(row, viewModel.SelectedRow);
        Assert.True(await viewModel.SelectInputAsync($"refs/heads/{prefix}"));
        Assert.Equal($"refs/heads/{prefix}", viewModel.Reference);
        Assert.Equal(sha, viewModel.CommitSha);
        Assert.True(await viewModel.SelectInputAsync($"refs/heads/{prefix}~0"));
        Assert.Equal(sha, viewModel.Reference);
        Assert.True(await viewModel.SelectInputAsync($"refs/heads/{uniqueName}"));
        Assert.Equal($"refs/heads/{uniqueName}", viewModel.Reference);
        Assert.True(await viewModel.SelectInputAsync(sha));
        Assert.Equal(sha, viewModel.Reference);
        Assert.True(await viewModel.SelectInputAsync(uniqueName));
        Assert.Equal($"refs/heads/{uniqueName}", viewModel.Reference);
    }

    [Fact]
    public async Task AmbiguousHexInput_PreservesWindowRegistryAndSelection()
    {
        using var repo = CreateRepo();
        var sha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var prefix = sha[..7];
        repo.Branch(prefix);
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var host = new FakeHost
        {
            Refs =
            [
                new RefInfo("main", RefKind.LocalBranch, sha),
                new RefInfo(prefix, RefKind.LocalBranch, sha),
            ],
        };
        var registry = new BrowserWindowRegistry<object>();
        var window = registry.Add(repo.RepoPath, "refs/heads/main", (_, _) => new object());
        var rekeyed = new List<string>();
        using var viewModel = new RepoBrowserViewModel(
            session, new RepoTreeCache(), host, "repo", BrowserReference.Named("refs/heads/main"),
            tryRekey: reference =>
            {
                rekeyed.Add(reference.Value);
                return registry.TryRekey(window, reference.Value, out _);
            });
        await viewModel.InitializeAsync();
        rekeyed.Clear();
        var row = viewModel.Rows.Cast<RepoTreeRow>().Single(entry => entry.Name == "a.txt");
        viewModel.SelectedRow = row;
        var rows = viewModel.Rows.Cast<RepoTreeRow>().ToArray();

        Assert.False(await viewModel.SelectInputAsync(prefix));

        Assert.Empty(rekeyed);
        Assert.Equal(1, registry.Count);
        Assert.True(registry.TryGet(repo.RepoPath, "refs/heads/main", out var registered));
        Assert.Same(window, registered);
        Assert.False(registry.TryGet(repo.RepoPath, prefix, out _));
        Assert.Equal("refs/heads/main", viewModel.Reference);
        Assert.Equal(sha, viewModel.CommitSha);
        Assert.Same(row, viewModel.SelectedRow);
        Assert.Equal(rows, viewModel.Rows.Cast<RepoTreeRow>());
    }

    [Fact]
    public async Task HexBranchAndTagWithSameName_RequireFullRefName()
    {
        using var repo = CreateRepo();
        const string name = "deadbeef";
        Assert.Empty(repo.Run("rev-parse", $"--disambiguate={name}").StandardOutput.Trim());
        repo.Branch(name);
        repo.Run("tag", name);
        var sha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var host = new FakeHost
        {
            Refs =
            [
                new RefInfo("main", RefKind.LocalBranch, sha),
                new RefInfo(name, RefKind.LocalBranch, sha),
                new RefInfo(name, RefKind.Tag, sha),
            ],
        };
        using var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), host, "repo", "main");
        await viewModel.InitializeAsync();

        Assert.False(await viewModel.SelectInputAsync(name));
        Assert.Contains("more than one ref", viewModel.Banner, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("refs/heads/main", viewModel.Reference);
        Assert.True(await viewModel.SelectInputAsync($"refs/heads/{name}"));
        Assert.Equal($"refs/heads/{name}", viewModel.Reference);
        Assert.True(await viewModel.SelectInputAsync($"refs/tags/{name}"));
        Assert.Equal($"refs/tags/{name}", viewModel.Reference);
        Assert.Equal(sha, viewModel.CommitSha);
    }

    [Fact]
    public async Task Sha64HexBranch_IsNotTreatedAsFullSnapshot()
    {
        using var repo = CreateRepo();
        const string branchName = "0000000000000000000000000000000000000000000000000000000000000000";
        Assert.Empty(repo.Run("rev-parse", $"--disambiguate={branchName}").StandardOutput.Trim());
        repo.Branch(branchName);
        var sha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var host = new FakeHost
        {
            Refs =
            [
                new RefInfo("main", RefKind.LocalBranch, sha),
                new RefInfo(branchName, RefKind.LocalBranch, sha),
            ],
        };
        using var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), host, "repo", "main");
        await viewModel.InitializeAsync();

        Assert.True(await viewModel.SelectInputAsync(branchName));
        Assert.Equal($"refs/heads/{branchName}", viewModel.Reference);
        Assert.Equal(sha, viewModel.CommitSha);
    }

    [Fact]
    public async Task Input_UnknownHexAndExpression_ShowsErrorAndPreservesState()
    {
        using var repo = CreateRepo();
        const string missingHex = "0123456789abcdef";
        Assert.Empty(repo.Run("rev-parse", $"--disambiguate={missingHex}").StandardOutput.Trim());
        var sha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var host = new FakeHost { Refs = [new RefInfo("main", RefKind.LocalBranch, sha)] };
        using var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), host, "repo", "main");
        await viewModel.InitializeAsync();
        var row = viewModel.Rows.Cast<RepoTreeRow>().Single(entry => entry.Name == "a.txt");
        viewModel.SelectedRow = row;
        var rows = viewModel.Rows.Cast<RepoTreeRow>().ToArray();

        Assert.False(await viewModel.SelectInputAsync(missingHex));
        Assert.True(viewModel.HasBanner);
        Assert.Equal("refs/heads/main", viewModel.Reference);
        Assert.Equal(sha, viewModel.CommitSha);
        Assert.Same(row, viewModel.SelectedRow);
        Assert.Equal(rows, viewModel.Rows.Cast<RepoTreeRow>());

        Assert.False(await viewModel.SelectInputAsync("refs/heads/missing"));
        Assert.True(viewModel.HasBanner);
        Assert.Equal("refs/heads/main", viewModel.Reference);
        Assert.Same(row, viewModel.SelectedRow);
    }

    [Fact]
    public async Task Sha256FortyCharacterPrefix_IsNotTreatedAsFullHash()
    {
        using var repo = new TempRepo();
        var path = Directory.CreateTempSubdirectory("woodpile-browser-sha256-prefix-").FullName;
        try
        {
            await repo.Runner.RunAsync(path, ["init", "--quiet", "-b", "main", "--object-format=sha256"], cancellationToken: TestContext.Current.CancellationToken);
            await repo.Runner.RunAsync(path, ["-c", "user.name=Test", "-c", "user.email=test@example.com", "commit", "--quiet", "--allow-empty", "-m", "First"], cancellationToken: TestContext.Current.CancellationToken);
            var sha = (await repo.Runner.RunAsync(path, ["rev-parse", "HEAD"], cancellationToken: TestContext.Current.CancellationToken)).StandardOutput.Trim();
            var prefix = sha[..40];
            const string plainBranch = "0000000000000000000000000000000000000000";
            Assert.Empty((await repo.Runner.RunAsync(path, ["rev-parse", $"--disambiguate={plainBranch}"], cancellationToken: TestContext.Current.CancellationToken)).StandardOutput.Trim());
            var session = await RepoSession.OpenAsync(repo.Runner, path, cancellationToken: TestContext.Current.CancellationToken);
            var host = new FakeHost { Refs = [new RefInfo("main", RefKind.LocalBranch, sha)] };
            using var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), host, "repo", "main");
            await viewModel.InitializeAsync();
            Assert.True(await viewModel.SelectInputAsync(prefix));
            Assert.Equal(sha, viewModel.Reference);
            Assert.Equal(sha, viewModel.CommitSha);
            Assert.True(await viewModel.SelectInputAsync(sha[..12]));
            Assert.Equal(sha, viewModel.Reference);
            await repo.Runner.RunAsync(path, ["branch", prefix], cancellationToken: TestContext.Current.CancellationToken);
            await repo.Runner.RunAsync(path, ["branch", plainBranch], cancellationToken: TestContext.Current.CancellationToken);
            host.Refs =
            [
                new RefInfo("main", RefKind.LocalBranch, sha),
                new RefInfo(prefix, RefKind.LocalBranch, sha),
                new RefInfo(plainBranch, RefKind.LocalBranch, sha),
            ];
            Assert.False(await viewModel.SelectInputAsync(prefix));
            Assert.Contains("full commit SHA", viewModel.Banner, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(sha, viewModel.Reference);
            Assert.True(await viewModel.SelectInputAsync(plainBranch));
            Assert.Equal($"refs/heads/{plainBranch}", viewModel.Reference);
            Assert.True(await viewModel.SelectInputAsync($"refs/heads/{prefix}"));
            Assert.Equal($"refs/heads/{prefix}", viewModel.Reference);
            Assert.True(await viewModel.SelectInputAsync(sha));
            Assert.Equal(sha, viewModel.Reference);
        }
        finally
        {
            TestDirectory.Delete(path);
        }
    }

    [Fact]
    public async Task InitializeAsync_Sha256FortyCharacterPrefix_ResolvesToFullSnapshot()
    {
        using var repo = new TempRepo();
        var path = Directory.CreateTempSubdirectory("woodpile-browser-sha256-prefix-").FullName;
        try
        {
            await repo.Runner.RunAsync(path, ["init", "--quiet", "-b", "main", "--object-format=sha256"], cancellationToken: TestContext.Current.CancellationToken);
            await repo.Runner.RunAsync(path, ["-c", "user.name=Test", "-c", "user.email=test@example.com", "commit", "--quiet", "--allow-empty", "-m", "First"], cancellationToken: TestContext.Current.CancellationToken);
            var sha = (await repo.Runner.RunAsync(path, ["rev-parse", "HEAD"], cancellationToken: TestContext.Current.CancellationToken)).StandardOutput.Trim();
            var session = await RepoSession.OpenAsync(repo.Runner, path, cancellationToken: TestContext.Current.CancellationToken);
            var host = new FakeHost { Refs = [new RefInfo("main", RefKind.LocalBranch, sha)] };
            using var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), host, "repo", sha[..40]);

            await viewModel.InitializeAsync();

            Assert.Equal(sha, viewModel.Reference);
            Assert.Equal(sha, viewModel.CommitSha);
            Assert.True(viewModel.IsAvailable);
            Assert.False(viewModel.HasBanner);
        }
        finally
        {
            TestDirectory.Delete(path);
        }
    }

    [Fact]
    public async Task InitializeAsync_Sha256Repository_UsesFullSnapshot()
    {
        using var repo = new TempRepo();
        var path = Directory.CreateTempSubdirectory("woodpile-browser-sha256-").FullName;
        try
        {
            await repo.Runner.RunAsync(path, ["init", "--quiet", "-b", "main", "--object-format=sha256"], cancellationToken: TestContext.Current.CancellationToken);
            await repo.Runner.RunAsync(path, ["-c", "user.name=Test", "-c", "user.email=test@example.com", "commit", "--quiet", "--allow-empty", "-m", "First"], cancellationToken: TestContext.Current.CancellationToken);
            var session = await RepoSession.OpenAsync(repo.Runner, path, cancellationToken: TestContext.Current.CancellationToken);
            var sha = (await repo.Runner.RunAsync(path, ["rev-parse", "HEAD"], cancellationToken: TestContext.Current.CancellationToken)).StandardOutput.Trim();
            using var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), new FakeHost(), "repo", sha);

            await viewModel.InitializeAsync();

            Assert.Equal(64, sha.Length);
            Assert.Equal(sha, viewModel.Reference);
            Assert.Equal(sha, viewModel.CommitSha);
            Assert.True(viewModel.IsAvailable);
        }
        finally
        {
            TestDirectory.Delete(path);
        }
    }

    [Fact]
    public async Task Input_RejectsAmbiguousNamesAndResolvesExpressionsAsSnapshots()
    {
        using var repo = CreateRepo();
        repo.Branch("shared");
        repo.Run("tag", "-a", "shared", "-m", "annotated");
        var sha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var host = new FakeHost
        {
            Refs =
            [
                new RefInfo("main", RefKind.LocalBranch, sha),
                new RefInfo("shared", RefKind.LocalBranch, sha),
                new RefInfo("shared", RefKind.Tag, sha),
                new RefInfo("heads/main", RefKind.Tag, sha),
                new RefInfo("HEAD", RefKind.Tag, sha),
                new RefInfo("origin/main", RefKind.RemoteBranch, sha),
            ],
        };
        using var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), host, "harbor", "main");
        await viewModel.InitializeAsync();
        Assert.Contains("refs/tags/shared", viewModel.PickerRefs);
        Assert.Contains("refs/remotes/origin/main", viewModel.PickerRefs);

        Assert.False(await viewModel.SelectInputAsync("shared"));
        Assert.Equal("refs/heads/main", viewModel.Reference);
        Assert.Contains("more than one ref", viewModel.Banner, StringComparison.OrdinalIgnoreCase);
        Assert.False(await viewModel.SelectInputAsync("shared~0"));
        Assert.False(await viewModel.SelectInputAsync("heads/main"));
        Assert.False(await viewModel.SelectInputAsync("HEAD"));
        Assert.False(await viewModel.SelectInputAsync("HEAD~0"));
        Assert.True(await viewModel.SelectInputAsync("refs/heads/shared"));
        Assert.Equal("refs/heads/shared", viewModel.Reference);
        Assert.Equal(sha, viewModel.CommitSha);
        Assert.True(await viewModel.SelectInputAsync("refs/tags/shared"));
        Assert.Equal("refs/tags/shared", viewModel.Reference);
        Assert.Equal(sha, viewModel.CommitSha);
        Assert.True(await viewModel.SelectInputAsync("main~0"));
        Assert.Equal(sha, viewModel.Reference);
        Assert.True(await viewModel.SelectInputAsync(sha[..10]));
        Assert.Equal(sha, viewModel.Reference);
    }

    [Fact]
    public async Task Input_BeforeRefsLoadedDoesNotGuessShortName()
    {
        using var repo = CreateRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        using var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), new FakeHost(), "harbor", "main");
        await viewModel.InitializeAsync();
        Assert.False(await viewModel.SelectInputAsync("main"));
        Assert.Equal("refs/heads/main", viewModel.Reference);
        Assert.Contains("loading", viewModel.Banner, StringComparison.OrdinalIgnoreCase);
    }
    [Fact]
    public async Task InitializeAsync_UnbornBranch_ShowsEmptyRepository()
    {
        using var repo = new TempRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        using var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), new FakeHost(), "harbor", "main");

        await viewModel.InitializeAsync();

        Assert.True(viewModel.IsAvailable);
        Assert.False(viewModel.HasBanner);
        Assert.Empty(viewModel.Rows);
        Assert.Equal("This repository has no commits.", viewModel.TreeHint);
    }

    [Fact]
    public async Task InitialIdentity_UsesFullBranchAndDetachedSnapshot()
    {
        using var repo = new TempRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var unborn = BrowserReference.FromHead(await session.ReadHeadAsync(TestContext.Current.CancellationToken));
        Assert.Equal("refs/heads/main", unborn.Value);
        Assert.False(unborn.IsSnapshot);

        repo.WriteFile("a.txt", "a\n");
        repo.Commit("First");
        var branch = BrowserReference.FromHead(await session.ReadHeadAsync(TestContext.Current.CancellationToken));
        Assert.Equal(unborn, branch);
        var sha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("checkout", "--detach", sha);
        var detached = BrowserReference.FromHead(await session.ReadHeadAsync(TestContext.Current.CancellationToken));
        Assert.True(detached.IsSnapshot);
        Assert.Equal(sha, detached.Value);
        Assert.NotEqual(branch, detached);
    }

    [Fact]
    public async Task InitializeAsync_Branch_ResolvesCommitAndBuildsTitle()
    {
        using var repo = CreateRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var head = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        using var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), new FakeHost(), "harbor", "main");

        await viewModel.InitializeAsync();

        Assert.Equal("Browse: harbor @ main", viewModel.Title);
        Assert.Equal(head, viewModel.CommitSha);
        Assert.Equal(head[..7], viewModel.ShortSha);
        Assert.True(viewModel.IsAvailable);
        Assert.False(viewModel.HasBanner);
    }

    [Fact]
    public async Task InitializeAsync_FullSha_ShowsShortShaInTitle()
    {
        using var repo = CreateRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var head = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        using var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), new FakeHost(), "harbor", head);

        await viewModel.InitializeAsync();

        Assert.Equal($"Browse: harbor @ {head[..7]}", viewModel.Title);
        Assert.Equal(head, viewModel.Reference);
        Assert.Equal(head, viewModel.CommitSha);
    }

    [Fact]
    public async Task InitializeAsync_UnknownRef_ShowsBannerAndIsNotAvailable()
    {
        using var repo = CreateRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        using var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), new FakeHost(), "harbor", "gone");

        await viewModel.InitializeAsync();

        Assert.False(viewModel.IsAvailable);
        Assert.Equal("The ref 'gone' was not found.", viewModel.Banner);
    }

    [Fact]
    public async Task RefreshAsync_RepositoryFolderRemoved_ShowsRepositoryNotAvailable()
    {
        var repo = CreateRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        using var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), new FakeHost(), "harbor", "main");
        await viewModel.InitializeAsync();
        repo.Dispose();

        await viewModel.RefreshAsync();

        Assert.False(viewModel.IsAvailable);
        Assert.Equal("The repository is not available.", viewModel.Banner);
    }

    [Fact]
    public async Task HostClosed_RaisesCloseRequested()
    {
        using var repo = CreateRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var host = new FakeHost();
        using var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), host, "harbor", "main");
        var requested = 0;
        viewModel.CloseRequested += () => requested++;

        host.RaiseClosed();

        Assert.Equal(1, requested);
    }

    [Fact]
    public async Task RefsChanged_BranchMoved_ReadsTheNewCommit()
    {
        using var repo = CreateRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var host = new FakeHost();
        using var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), host, "harbor", "main");
        await viewModel.InitializeAsync();
        var first = viewModel.CommitSha;
        repo.WriteFile("b.txt", "b\n");
        repo.Commit("Second");
        var second = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

        host.RaiseRefsChanged();
        await WaitUntilAsync(() => viewModel.CommitSha == second);

        Assert.NotEqual(first, second);
        Assert.Equal(second, viewModel.CommitSha);
    }

    [Fact]
    public async Task RefsChanged_HandsTheBackgroundTaskToTheObserver()
    {
        using var repo = CreateRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var host = new FakeHost();
        var observed = new List<Task>();
        using var viewModel = new RepoBrowserViewModel(
            session, new RepoTreeCache(), host, "harbor", "main", observeBackground: observed.Add);

        host.RaiseRefsChanged();

        var task = Assert.Single(observed);
        await task;
    }

    [Fact]
    public async Task RefsChanged_FullShaDoesNotReloadSnapshot()
    {
        using var repo = CreateRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var host = new FakeHost();
        var observed = new List<Task>();
        var sha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        using var viewModel = new RepoBrowserViewModel(
            session, new RepoTreeCache(), host, "harbor", sha, observeBackground: observed.Add);
        await viewModel.InitializeAsync();

        host.RaiseRefsChanged();

        Assert.Empty(observed);
        Assert.Equal(sha, viewModel.CommitSha);
    }

    [Fact]
    public async Task Dispose_UnsubscribesFromTheTabAndIgnoresLaterEvents()
    {
        using var repo = CreateRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var host = new FakeHost();
        var viewModel = new RepoBrowserViewModel(session, new RepoTreeCache(), host, "harbor", "main");
        var requested = 0;
        viewModel.CloseRequested += () => requested++;
        Assert.True(host.HasSubscribers);

        viewModel.Dispose();
        host.RaiseRefsChanged();
        host.RaiseClosed();

        Assert.False(host.HasSubscribers);
        Assert.Equal(0, requested);
    }

    [Fact]
    public async Task OpenAndClose_20Times_FreesTheModel()
    {
        using var repo = CreateRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var host = new FakeHost();
        var cache = new RepoTreeCache();
        var references = new List<WeakReference>();
        for (var i = 0; i < 20; i++)
        {
            references.AddRange(await OpenAndCloseAsync(session, cache, host));
        }

        Assert.False(host.HasSubscribers);
        // A call that ends late can hold a model for a moment.
        await WaitUntilAsync(() =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            return references.All(reference => !reference.IsAlive);
        });

        Assert.True(cache.Count > 0);
        Assert.All(references, reference => Assert.False(reference.IsAlive));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference[]> OpenAndCloseAsync(RepoSession session, RepoTreeCache cache, FakeHost host)
    {
        var viewModel = new RepoBrowserViewModel(session, cache, host, "harbor", "main");
        await viewModel.InitializeAsync();
        var folder = viewModel.Rows.RowAt(0);
        await viewModel.ExpandAsync(folder);
        viewModel.SelectedRow = viewModel.Rows.RowAt(1);
        await viewModel.RefreshAsync();
        var rows = viewModel.Rows;
        var row = viewModel.Rows.RowAt(0);
        viewModel.Dispose();
        return [new WeakReference(viewModel), new WeakReference(rows), new WeakReference(row)];
    }

    private static TempRepo CreateRepo() =>
        SharedStart.Create(nameof(RepoBrowserViewModelTests), repo =>
        {
            repo.WriteFile("a.txt", "a\n");
            repo.WriteFile("lib/b.txt", "b\n");
            repo.Commit("First");
        });

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        Assert.True(condition(), "The condition was not met in 10 seconds.");
    }

    private sealed class FakeHost : IRepoBrowserHost
    {
        public event Action? RefsChanged;

        public event Action? Closed;

        public bool HasSubscribers => RefsChanged is not null || Closed is not null;

        public IReadOnlyList<RefInfo>? Refs { get; set; }

        public IReadOnlyList<RefInfo>? GetBrowserRefs() => Refs;

        public void RaiseRefsChanged() => RefsChanged?.Invoke();

        public void RaiseClosed() => Closed?.Invoke();
    }
}
