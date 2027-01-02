using System.Runtime.CompilerServices;
using System.Text;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.App.Highlighting;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class RepoBrowserContentsTests
{
    private const int TwoMiB = 2 * 1024 * 1024;

    [Fact]
    public async Task RootAndFolderContents_ListDirectChildrenWithSizesAndShareTheCache()
    {
        using var repo = SharedStart.Create(nameof(RootAndFolderContents_ListDirectChildrenWithSizesAndShareTheCache), start =>
        {
            start.WriteFile("docs/readme.md", "12345");
            start.WriteFile("src/lib/a.cs", "abc");
            start.WriteFile("alpha.txt", "a");
            start.WriteFile("Zeta.txt", "zz");
            start.WriteFile($"{new string('l', 50)}/{new string('f', 70)}.txt", "long");
            start.Commit("First");
        });
        var cache = new RepoTreeCache();
        await using var browser = await OpenAsync(repo, cache: cache);
        var viewModel = browser.ViewModel;
        await WaitUntilAsync(() => !viewModel.IsContentsLoading);

        Assert.True(viewModel.IsContentsFolder);
        Assert.Equal(
            ["docs", new string('l', 50), "src", "alpha.txt", "Zeta.txt"],
            viewModel.ContentsEntries.Select(entry => entry.Name).ToArray());
        Assert.All(viewModel.ContentsEntries, entry => Assert.DoesNotContain('/', entry.Path));
        Assert.Equal("Folder", viewModel.ContentsEntries.Single(entry => entry.Name == "docs").Details);
        Assert.Equal("Folder", viewModel.ContentsEntries.Single(entry => entry.Name == "src").Details);
        Assert.Equal("File, 1 B", viewModel.ContentsEntries.Single(entry => entry.Name == "alpha.txt").Details);

        var longFolder = viewModel.Rows.Cast<RepoTreeRow>().Single(row => row.Name == new string('l', 50));
        cache.Set(longFolder.Oid, [new TreeEntry("100644", TreeEntryKind.Blob, "fake-oid", 7, "from-cache.txt")]);
        viewModel.SelectedRow = longFolder;
        await WaitUntilAsync(() => !viewModel.IsContentsLoading);
        var cached = Assert.Single(viewModel.ContentsEntries);
        Assert.Equal("from-cache.txt", cached.Name);
        Assert.Equal($"{new string('l', 50)}/from-cache.txt", cached.Path);
        Assert.Equal("File, 7 B", cached.Details);

        await viewModel.SelectPathAsync("src/lib");
        await WaitUntilAsync(() => viewModel.SelectedRow?.Path == "src/lib" && !viewModel.IsContentsLoading);
        var source = Assert.Single(viewModel.ContentsEntries);
        Assert.Equal("src/lib/a.cs", source.Path);
        Assert.Equal("File, 3 B", source.Details);

        var docs = viewModel.Rows.Cast<RepoTreeRow>().Single(row => row.Name == "docs");
        cache.Set(docs.Oid, []);
        viewModel.SelectedRow = docs;
        await WaitUntilAsync(() => !viewModel.IsContentsLoading);
        Assert.True(viewModel.IsContentsFolder);
        Assert.Empty(viewModel.ContentsEntries);
        Assert.Equal("This folder is empty.", viewModel.ContentsMessage);
    }

    [Fact]
    public async Task UnbornRepository_RootShowsNoCommits()
    {
        using var repo = new TempRepo();
        await using var browser = await OpenAsync(repo);
        var viewModel = browser.ViewModel;

        await WaitUntilAsync(() => !viewModel.IsContentsLoading);

        Assert.True(viewModel.IsContentsFolder);
        Assert.Equal("This repository has no commits.", viewModel.ContentsMessage);
        Assert.Empty(viewModel.ContentsEntries);
        Assert.Null(viewModel.CurrentSelection);
    }

    [Fact]
    public async Task FileContents_ShowTextEmptyBinaryLargeLfsAndSymlinkFromGit()
    {
        using var repo = new TempRepo();
        repo.Run("config", "--local", "core.autocrlf", "false");
        File.WriteAllBytes(Path.Combine(repo.RepoPath, "text.txt"),
            [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes("один\r\ntwo\r\n")]);
        repo.WriteFile("empty.txt", string.Empty);
        File.WriteAllBytes(Path.Combine(repo.RepoPath, "bin.dat"), [1, 0, 2, 3]);
        repo.WriteFile("exact2m.txt", new string('x', TwoMiB));
        repo.WriteFile("over2m.txt", new string('y', TwoMiB + 1));
        repo.WriteFile("big.psd", "version https://git-lfs.github.com/spec/v1\noid sha256:abc\nsize 12345\n");
        repo.WriteFile("link-source", "dir/file.txt");
        var blob = repo.Run("hash-object", "-w", "link-source").StandardOutput.Trim();
        File.Delete(Path.Combine(repo.RepoPath, "link-source"));
        repo.Run("add", "-A");
        repo.Run("update-index", "--add", "--cacheinfo", "120000", blob, "link");
        repo.Run("commit", "--quiet", "-m", "First");
        await using var browser = await OpenAsync(repo);
        var viewModel = browser.ViewModel;
        await WaitUntilAsync(() => !viewModel.IsContentsLoading);

        await SelectRootRowAsync(viewModel, "text.txt");
        Assert.False(viewModel.IsContentsFolder);
        Assert.Equal(["один", "two"], viewModel.ContentsLines);
        Assert.Equal(string.Empty, viewModel.ContentsMessage);
        Assert.Equal(string.Empty, viewModel.ContentsNotice);

        await SelectRootRowAsync(viewModel, "empty.txt");
        Assert.Null(viewModel.ContentsLines);
        Assert.Equal("The file is empty.", viewModel.ContentsMessage);

        await SelectRootRowAsync(viewModel, "bin.dat");
        Assert.Null(viewModel.ContentsLines);
        Assert.Equal("Binary file", viewModel.ContentsMessage);

        await SelectRootRowAsync(viewModel, "exact2m.txt");
        var exact = Assert.Single(viewModel.ContentsLines!);
        Assert.Equal(TwoMiB, exact.Length);
        Assert.Equal(string.Empty, viewModel.ContentsMessage);

        await SelectRootRowAsync(viewModel, "over2m.txt");
        Assert.Null(viewModel.ContentsLines);
        Assert.Equal("File is larger than 2 MB", viewModel.ContentsMessage);

        await SelectRootRowAsync(viewModel, "big.psd");
        Assert.Equal("Git LFS pointer. The content is not downloaded.", viewModel.ContentsNotice);
        Assert.Equal(["version https://git-lfs.github.com/spec/v1", "oid sha256:abc", "size 12345"], viewModel.ContentsLines);
        Assert.Equal(string.Empty, viewModel.ContentsMessage);

        var link = await SelectRootRowAsync(viewModel, "link");
        Assert.Equal(TreeEntryKind.Symlink, link.Kind);
        Assert.Equal(["dir/file.txt"], viewModel.ContentsLines);
    }

    [Fact]
    public async Task FileContents_RemovesOnlyTheCrOfCrLfAndPreservesOtherCarriageReturns()
    {
        using var repo = new TempRepo();
        repo.Run("config", "--local", "core.autocrlf", "false");
        repo.WriteFile("a.txt", "a\r\r\nb\r");
        repo.Commit("First");
        await using var browser = await OpenAsync(repo);
        await SelectRootRowAsync(browser.ViewModel, "a.txt");
        Assert.Equal(["a\r", "b\r"], browser.ViewModel.ContentsLines);
        browser.ViewModel.CurrentContentsLine = 2;
        Assert.Equal("b\r", browser.ViewModel.CurrentContentsLineText);
    }

    [Fact]
    public async Task FolderContents_ListSymlinkAndSubmoduleRows_AndDoNotReadSubmoduleAsBlob()
    {
        using var repo = new TempRepo();
        repo.WriteFile("base.txt", "base");
        repo.Commit("Base");
        var commit = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("special/file.txt", "x");
        repo.WriteFile("target-source", "target/path");
        var blob = repo.Run("hash-object", "-w", "target-source").StandardOutput.Trim();
        File.Delete(Path.Combine(repo.RepoPath, "target-source"));
        repo.Run("add", "-A");
        repo.Run("update-index", "--add", "--cacheinfo", "120000", blob, "special/link");
        repo.Run("update-index", "--add", "--cacheinfo", "160000", commit, "special/sub");
        repo.Run("commit", "--quiet", "-m", "Special");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var calls = new List<string>();
        var observed = new List<Task>();
        using var viewModel = CreateControlled(session, new Host(), BrowserReference.Named("refs/heads/main"),
            observeChild: task => observed.Add(task),
            readBlob: (oid, size, maxBytes, token) =>
            {
                calls.Add(oid);
                return Task.FromResult(new BlobContent(BlobContentKind.Text, "target/path", 11));
            });
        await viewModel.InitializeAsync();
        await WaitUntilAsync(() => !viewModel.IsContentsLoading);

        var special = viewModel.Rows.Cast<RepoTreeRow>().Single(row => row.Name == "special");
        viewModel.SelectedRow = special;
        await WaitUntilAsync(() => !viewModel.IsContentsLoading && viewModel.HasContentsEntries);
        Assert.Equal(["file.txt", "link", "sub"], viewModel.ContentsEntries.Select(entry => entry.Name));
        var file = viewModel.ContentsEntries.Single(entry => entry.Name == "file.txt");
        var link = viewModel.ContentsEntries.Single(entry => entry.Name == "link");
        var submodule = viewModel.ContentsEntries.Single(entry => entry.Name == "sub");
        Assert.Equal("File, 1 B", file.Details);
        Assert.Equal("Symbolic link", link.Details);
        Assert.Equal($"Submodule at {commit[..7]}", submodule.Details);
        Assert.Equal(TreeEntryKind.Symlink, link.Kind);
        Assert.Equal(TreeEntryKind.Submodule, submodule.Kind);
        Assert.Empty(calls);

        await viewModel.OpenContentsEntryAsync(link);
        await WaitUntilAsync(() => viewModel.SelectedRow?.Path == "special/link" && !viewModel.IsContentsLoading);
        Assert.Equal(["target/path"], viewModel.ContentsLines);
        Assert.Single(calls);

        await viewModel.OpenContentsEntryAsync(submodule);
        await WaitUntilAsync(() => viewModel.SelectedRow?.Path == "special/sub" && !viewModel.IsContentsLoading);
        Assert.Null(viewModel.ContentsLines);
        Assert.Contains("Submodule at", viewModel.ContentsMessage);
        Assert.Single(calls);
        Assert.False(viewModel.CanBlame);
    }

    [Fact]
    public async Task ContentsLoadingHint_Delays_ThenShows_AndClearsOnSuccessCancelAndDispose()
    {
        using var repo = SharedStart.Create(nameof(ContentsLoadingHint_Delays_ThenShows_AndClearsOnSuccessCancelAndDispose), start =>
        {
            start.WriteFile("a.txt", "A");
            start.WriteFile("b.txt", "B");
            start.WriteFile("c.txt", "C");
            start.WriteFile("folder/d.txt", "D");
            start.Commit("First");
        });
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var dependencies = new TestDependencies();
        var calls = new List<ReadCall>();
        var observed = new List<Task>();
        using var viewModel = CreateControlled(session, new Host(), BrowserReference.Named("refs/heads/main"),
            observeChild: task => observed.Add(task),
            dependencies: dependencies.Create(),
            readBlob: (oid, size, maxBytes, token) =>
            {
                var call = new ReadCall(oid, size, maxBytes, token);
                calls.Add(call);
                return call.Source.Task;
            });
        await viewModel.InitializeAsync();
        await WaitUntilAsync(() => !viewModel.IsContentsLoading);
        var timer = Assert.Single(dependencies.Ui.Timers);
        Assert.False(timer.IsEnabled);
        Assert.False(viewModel.ShowContentsLoading);

        var rowA = viewModel.Rows.Cast<RepoTreeRow>().Single(row => row.Name == "a.txt");
        var rowB = viewModel.Rows.Cast<RepoTreeRow>().Single(row => row.Name == "b.txt");
        var rowC = viewModel.Rows.Cast<RepoTreeRow>().Single(row => row.Name == "c.txt");
        viewModel.SelectedRow = rowA;
        Assert.True(viewModel.IsContentsLoading);
        Assert.False(viewModel.ShowContentsLoading);
        Assert.Equal("Loading file...", viewModel.ContentsLoadingText);
        Assert.True(timer.IsEnabled);
        timer.Tick();
        Assert.True(viewModel.ShowContentsLoading);
        Assert.False(timer.IsEnabled);

        calls[0].Source.SetResult(new BlobContent(BlobContentKind.Text, "A\n", 2));
        await WaitUntilAsync(() => !viewModel.IsContentsLoading);
        Assert.False(viewModel.ShowContentsLoading);
        Assert.Equal(["A"], viewModel.ContentsLines);
        Assert.False(timer.IsEnabled);

        viewModel.SelectedRow = rowB;
        Assert.True(timer.IsEnabled);
        Assert.False(viewModel.ShowContentsLoading);
        timer.Tick();
        Assert.True(viewModel.ShowContentsLoading);
        var folder = viewModel.Rows.Cast<RepoTreeRow>().Single(row => row.Name == "folder");
        viewModel.SelectedRow = folder;
        Assert.True(calls[1].Token.IsCancellationRequested);
        Assert.False(viewModel.ShowContentsLoading);
        Assert.Equal("Loading folder...", viewModel.ContentsLoadingText);
        await WaitUntilAsync(() => !viewModel.IsContentsLoading && viewModel.HasContentsEntries);
        Assert.False(viewModel.ShowContentsLoading);
        Assert.Equal(["folder/d.txt"], viewModel.ContentsEntries.Select(entry => entry.Path));
        calls[1].Source.SetResult(new BlobContent(BlobContentKind.Text, "B late\n", 7));
        await Task.WhenAll(observed.ToArray());
        Assert.True(viewModel.IsContentsFolder);
        Assert.False(viewModel.HasContentsLines);

        var sawHint = false;
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(viewModel.ShowContentsLoading) && viewModel.ShowContentsLoading)
            {
                sawHint = true;
            }
        };
        viewModel.SelectedRow = rowC;
        calls[2].Source.SetResult(new BlobContent(BlobContentKind.Text, "C\n", 2));
        await WaitUntilAsync(() => !viewModel.IsContentsLoading && viewModel.HasContentsLines);
        Assert.False(sawHint);
        Assert.False(viewModel.ShowContentsLoading);
        Assert.False(timer.IsEnabled);

        viewModel.SelectedRow = rowB;
        timer.Tick();
        Assert.True(viewModel.ShowContentsLoading);
        var pending = calls[3];
        viewModel.Dispose();
        pending.Source.SetResult(new BlobContent(BlobContentKind.Text, "late\n", 5));
        await Task.WhenAll(observed.ToArray());
        Assert.True(pending.Token.IsCancellationRequested);
        Assert.False(viewModel.ShowContentsLoading);
        Assert.False(timer.IsEnabled);
    }

    [Fact]
    public async Task ControlledFileRead_OutOfOrderAndFolderSwitch_PublishesOnlyTheCurrentNode()
    {
        using var repo = SharedStart.Create(nameof(ControlledFileRead_OutOfOrderAndFolderSwitch_PublishesOnlyTheCurrentNode), start =>
        {
            start.WriteFile("a.txt", "A");
            start.WriteFile("b.txt", "B");
            start.WriteFile("folder/c.txt", "C");
            start.Commit("First");
        });
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var calls = new List<ReadCall>();
        var observed = new List<Task>();
        using var viewModel = CreateControlled(session, new Host(), BrowserReference.Named("refs/heads/main"),
            observeChild: task => observed.Add(task),
            readBlob: (oid, size, maxBytes, token) =>
            {
                var call = new ReadCall(oid, size, maxBytes, token);
                calls.Add(call);
                return call.Source.Task;
            });
        await viewModel.InitializeAsync();
        await WaitUntilAsync(() => !viewModel.IsContentsLoading);

        var rowA = viewModel.Rows.Cast<RepoTreeRow>().Single(row => row.Name == "a.txt");
        var rowB = viewModel.Rows.Cast<RepoTreeRow>().Single(row => row.Name == "b.txt");
        viewModel.SelectedRow = rowA;
        Assert.True(viewModel.IsContentsLoading);
        var first = Assert.Single(calls);
        Assert.Equal(rowA.Oid, first.Oid);
        Assert.Equal(rowA.Size, first.Size);
        Assert.Equal(TwoMiB, first.MaxBytes);
        Assert.False(first.Token.IsCancellationRequested);

        viewModel.SelectedRow = rowB;
        Assert.True(first.Token.IsCancellationRequested);
        var second = calls[1];
        Assert.Equal(rowB.Oid, second.Oid);
        second.Source.SetResult(new BlobContent(BlobContentKind.Text, "B\nline two\n", 9));
        await WaitUntilAsync(() => !viewModel.IsContentsLoading);
        Assert.Equal(["B", "line two"], viewModel.ContentsLines);
        viewModel.CurrentContentsLine = 2;
        Assert.Equal("line two", viewModel.CurrentContentsLineText);

        first.Source.SetResult(new BlobContent(BlobContentKind.Text, "A late\n", 7));
        await Task.WhenAll(observed.ToArray());
        Assert.Equal(["B", "line two"], viewModel.ContentsLines);

        viewModel.SelectedRow = rowA;
        var third = calls[2];
        var folder = viewModel.Rows.Cast<RepoTreeRow>().Single(row => row.Name == "folder");
        viewModel.SelectedRow = folder;
        Assert.True(third.Token.IsCancellationRequested);
        await WaitUntilAsync(() => !viewModel.IsContentsLoading && viewModel.ContentsEntries.Count == 1);
        Assert.True(viewModel.IsContentsFolder);
        Assert.Equal("folder/c.txt", Assert.Single(viewModel.ContentsEntries).Path);
        third.Source.SetResult(new BlobContent(BlobContentKind.Text, "A late\n", 7));
        await Task.WhenAll(observed.ToArray());
        Assert.Null(viewModel.ContentsLines);
        Assert.Equal("folder/c.txt", Assert.Single(viewModel.ContentsEntries).Path);
    }

    [Fact]
    public async Task Refresh_CancelsPendingFileReadAndIgnoresLateResult()
    {
        using var repo = SharedStart.Create(nameof(Refresh_CancelsPendingFileReadAndIgnoresLateResult), start =>
        {
            start.WriteFile("a.txt", "A");
            start.Commit("First");
        });
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var calls = new List<ReadCall>();
        var observed = new List<Task>();
        using var viewModel = CreateControlled(session, new Host(), BrowserReference.Named("refs/heads/main"),
            observeChild: task => observed.Add(task),
            readBlob: (oid, size, maxBytes, token) =>
            {
                var call = new ReadCall(oid, size, maxBytes, token);
                calls.Add(call);
                return call.Source.Task;
            });
        await viewModel.InitializeAsync();
        await WaitUntilAsync(() => !viewModel.IsContentsLoading);
        viewModel.SelectedRow = viewModel.Rows.Cast<RepoTreeRow>().Single(row => row.Name == "a.txt");
        var oldRead = Assert.Single(calls);

        await viewModel.RefreshAsync();

        Assert.True(oldRead.Token.IsCancellationRequested);
        var newRead = calls[1];
        Assert.False(newRead.Token.IsCancellationRequested);
        newRead.Source.SetResult(new BlobContent(BlobContentKind.Text, "new\n", 4));
        await WaitUntilAsync(() => !viewModel.IsContentsLoading);
        oldRead.Source.SetResult(new BlobContent(BlobContentKind.Text, "old\n", 4));
        await Task.WhenAll(observed.ToArray());
        Assert.Equal(["new"], viewModel.ContentsLines);
    }

    [Fact]
    public async Task Dispose_CancelsPendingReadAndLateResultDoesNotPublish()
    {
        using var repo = SharedStart.Create(nameof(Dispose_CancelsPendingReadAndLateResultDoesNotPublish), start =>
        {
            start.WriteFile("a.txt", "A");
            start.Commit("First");
        });
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var host = new Host();
        var calls = new List<ReadCall>();
        var observed = new List<Task>();
        var viewModel = CreateControlled(session, host, BrowserReference.Named("refs/heads/main"),
            observeChild: task => observed.Add(task),
            readBlob: (oid, size, maxBytes, token) =>
            {
                var call = new ReadCall(oid, size, maxBytes, token);
                calls.Add(call);
                return call.Source.Task;
            });
        await viewModel.InitializeAsync();
        await WaitUntilAsync(() => !viewModel.IsContentsLoading);
        viewModel.SelectedRow = viewModel.Rows.Cast<RepoTreeRow>().Single(row => row.Name == "a.txt");
        var read = Assert.Single(calls);
        var changed = 0;
        viewModel.PropertyChanged += (_, _) => changed++;
        var beforeDispose = changed;

        viewModel.Dispose();
        read.Source.SetResult(new BlobContent(BlobContentKind.Text, "late\n", 5));
        await Task.WhenAll(observed.ToArray());

        Assert.True(read.Token.IsCancellationRequested);
        Assert.False(host.HasSubscribers);
        Assert.Null(viewModel.ContentsLines);
        Assert.Equal(beforeDispose, changed);
    }

    [Fact]
    public async Task ReadError_IsReportedThroughDescribeErrorAndKeepsSelection()
    {
        using var repo = SharedStart.Create(nameof(ReadError_IsReportedThroughDescribeErrorAndKeepsSelection), start =>
        {
            start.WriteFile("a.txt", "A");
            start.Commit("First");
        });
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var observed = new List<Task>();
        using var viewModel = CreateControlled(session, new Host(), BrowserReference.Named("refs/heads/main"),
            describeError: (summary, exception) => $"{summary} {exception.Message}",
            observeChild: task => observed.Add(task),
            readBlob: (_, _, _, _) => Task.FromException<BlobContent>(new IOException("disk is unreadable")));
        await viewModel.InitializeAsync();
        await WaitUntilAsync(() => !viewModel.IsContentsLoading);
        var row = viewModel.Rows.Cast<RepoTreeRow>().Single(entry => entry.Name == "a.txt");

        viewModel.SelectedRow = row;
        await WaitUntilAsync(() => !viewModel.IsContentsLoading);
        await Task.WhenAll(observed.ToArray());

        Assert.Equal("Could not read the file. Try again. disk is unreadable", viewModel.ContentsMessage);
        Assert.Same(row, viewModel.SelectedRow);
        Assert.Null(viewModel.ContentsLines);
    }

    [Fact]
    public async Task Blame_UsesTheFixedCommit_ReturnsToContents_IsHiddenForFolders_AndCallsAddressedOptimize()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "old\n");
        repo.WriteFile("docs/readme.md", "r\n");
        repo.Commit("First");
        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Branch("snap");
        repo.WriteFile("a.txt", "new\n");
        repo.Commit("Second");
        var second = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var dependencies = new TestDependencies();
        await using var browser = await OpenAsync(repo, session: session, reference: "refs/heads/snap", dependencies: dependencies.Create());
        var viewModel = browser.ViewModel;
        await WaitUntilAsync(() => !viewModel.IsContentsLoading);
        await SelectRootRowAsync(viewModel, "a.txt");
        Assert.Null(viewModel.Blame);
        Assert.Equal(0, dependencies.Optimizes);

        viewModel.DetailMode = BrowserDetailMode.Blame;
        var blame = Assert.IsType<BlameViewModel>(viewModel.Blame);
        await WaitUntilAsync(() => blame.State == BlameState.Ready);
        Assert.True(blame.ShowCommitEnabled);
        Assert.Equal("a.txt", blame.Path);
        Assert.Equal($"at {first[..7]}", blame.RevisionText);
        Assert.Equal(["old"], blame.Lines);
        Assert.All(blame.Model!.Commits, commit => Assert.Equal(first, commit.Sha));

        blame.CloseCommand.Execute(null);
        Assert.Equal(BrowserDetailMode.Contents, viewModel.DetailMode);
        Assert.Null(viewModel.Blame);
        Assert.Equal(BlameState.Idle, blame.State);
        Assert.Null(blame.Lines);
        Assert.Null(blame.Model);
        await WaitUntilAsync(() => !viewModel.IsContentsLoading);
        Assert.Equal(["old"], viewModel.ContentsLines);

        viewModel.DetailMode = BrowserDetailMode.Blame;
        await WaitUntilAsync(() => viewModel.Blame == blame && blame.State == BlameState.Ready);
        viewModel.SelectedRow = viewModel.Rows.Cast<RepoTreeRow>().Single(row => row.Name == "docs");
        Assert.Equal(BrowserDetailMode.Contents, viewModel.DetailMode);
        Assert.False(viewModel.CanBlame);
        Assert.Null(viewModel.Blame);
        Assert.Equal(BlameState.Idle, blame.State);
        viewModel.DetailMode = BrowserDetailMode.Blame;
        Assert.Equal(BrowserDetailMode.Contents, viewModel.DetailMode);
        await WaitUntilAsync(() => !viewModel.IsContentsLoading);
        Assert.Equal("docs/readme.md", Assert.Single(viewModel.ContentsEntries).Path);

        viewModel.DetailMode = BrowserDetailMode.History;
        var modeChanges = 0;
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(RepoBrowserViewModel.DetailMode))
            {
                modeChanges++;
            }
        };
        viewModel.DetailMode = (BrowserDetailMode)99;
        Assert.Equal(BrowserDetailMode.History, viewModel.DetailMode);
        Assert.Equal(0, modeChanges);

        await SelectRootRowAsync(viewModel, "a.txt");
        viewModel.DetailMode = BrowserDetailMode.Blame;
        await WaitUntilAsync(() => viewModel.Blame == blame && blame.State == BlameState.Ready);
        Assert.Same(blame, viewModel.Blame);
        blame.OptimizeCommand.Execute(null);
        Assert.Equal(1, dependencies.Optimizes);

        Assert.True(await viewModel.SelectInputAsync(second));
        await WaitUntilAsync(() => viewModel.CommitSha == second);
        await WaitUntilAsync(() => viewModel.Blame == blame && blame.State == BlameState.Ready &&
                                  blame.RevisionText == $"at {second[..7]}");
        Assert.Equal(["new"], blame.Lines);
        Assert.All(blame.Model!.Commits, commit => Assert.Equal(second, commit.Sha));

        Assert.True(await viewModel.SelectInputAsync(first));
        await WaitUntilAsync(() => viewModel.CommitSha == first);
        await WaitUntilAsync(() => viewModel.Blame == blame && blame.State == BlameState.Ready &&
                                  blame.RevisionText == $"at {first[..7]}");
        Assert.Equal(first, viewModel.Reference);
        Assert.Equal(["old"], blame.Lines);

        viewModel.Dispose();
        blame.OptimizeCommand.Execute(null);
        Assert.Equal(1, dependencies.Optimizes);
        Assert.False(browser.Host.HasSubscribers);
        Assert.Equal(BlameState.Idle, blame.State);
        Assert.Null(blame.Lines);
    }

    [Fact]
    public async Task OpenAndClose20Cycles_WithContentsAndBlame_ReleasesModelsAndRows()
    {
        using var repo = SharedStart.Create(nameof(OpenAndClose20Cycles_WithContentsAndBlame_ReleasesModelsAndRows), start =>
        {
            start.WriteFile("a.txt", "one\ntwo\n");
            start.Commit("First");
        });
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var cache = new RepoTreeCache();
        var references = new List<WeakReference>();
        for (var i = 0; i < 20; i++)
        {
            references.AddRange(await RunCycleAsync(session, cache));
        }

        // A call that ends late can hold a model for a moment.
        await WaitUntilAsync(() =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            return references.All(reference => !reference.IsAlive);
        });

        Assert.All(references, reference => Assert.False(reference.IsAlive));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference[]> RunCycleAsync(RepoSession session, RepoTreeCache cache)
    {
        var ui = new InlineUiDispatcher();
        var syntax = new SyntaxService(ui, HighlightFixture.CreateLoader(_ => { }), _ => { });
        var dependencies = new RepoBrowserDependencies(ui, syntax, new DiffDisplayViewModel(), () => Task.CompletedTask);
        var host = new Host();
        var observed = new List<Task>();
        var viewModel = new RepoBrowserViewModel(
            session, cache, host, "harbor", BrowserReference.Named("refs/heads/main"),
            observeBackground: task => observed.Add(task), dependencies: dependencies);
        await viewModel.InitializeAsync();
        await WaitUntilAsync(() => !viewModel.IsContentsLoading);
        viewModel.SelectedRow = viewModel.Rows.Cast<RepoTreeRow>().Single(row => row.Name == "a.txt");
        await WaitUntilAsync(() => !viewModel.IsContentsLoading && viewModel.HasContentsLines);
        var lines = viewModel.ContentsLines;
        viewModel.DetailMode = BrowserDetailMode.Blame;
        var blame = Assert.IsType<BlameViewModel>(viewModel.Blame);
        await WaitUntilAsync(() => blame.State == BlameState.Ready);
        Assert.Equal(["one", "two"], blame.Lines);
        Assert.Null(viewModel.ContentsLines);

        var rows = viewModel.Rows;
        var row = viewModel.SelectedRow;
        var blameLines = blame.Lines;
        var model = blame.Model;
        var references = new[]
        {
            new WeakReference(viewModel),
            new WeakReference(rows),
            new WeakReference(row),
            new WeakReference(lines),
            new WeakReference(blame),
            new WeakReference(blameLines),
            new WeakReference(model),
            new WeakReference(dependencies),
            new WeakReference(ui),
        };

        viewModel.Dispose();
        await Task.WhenAll(observed);
        await ui.WaitForObservedAsync();
        Assert.False(host.HasSubscribers);
        Assert.Equal(BlameState.Idle, blame.State);
        Assert.Null(blame.Lines);
        Assert.Null(blame.Model);
        return references;
    }

    private static async Task<Browser> OpenAsync(
        TempRepo repo,
        string reference = "main",
        RepoTreeCache? cache = null,
        RepoSession? session = null,
        RepoBrowserDependencies? dependencies = null)
    {
        session ??= await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var host = new Host();
        var viewModel = new RepoBrowserViewModel(
            session, cache ?? new RepoTreeCache(), host, "harbor",
            BrowserReference.FromInitialReference(reference), dependencies: dependencies);
        await viewModel.InitializeAsync();
        return new Browser(viewModel, host);
    }

    private static RepoBrowserViewModel CreateControlled(
        RepoSession session,
        Host host,
        BrowserReference reference,
        Func<string, Exception, string>? describeError = null,
        Action<Task>? observeChild = null,
        Func<string, long, int, CancellationToken, Task<BlobContent>>? readBlob = null,
        RepoBrowserDependencies? dependencies = null)
    {
        var ops = new RepoTreeOps(session.Runner);
        return new RepoBrowserViewModel(
            session, new RepoTreeCache(), host, "harbor", reference,
            _ => true,
            (value, token) => ops.ResolveCommitAsync(session.RepoPath, value, token),
            (treeish, token) => ops.ListAsync(session.RepoPath, treeish, token),
            describeError: describeError,
            dependencies: dependencies,
            readBlob: readBlob,
            observeChild: observeChild);
    }

    private static async Task<RepoTreeRow> SelectRootRowAsync(RepoBrowserViewModel viewModel, string name)
    {
        var row = viewModel.Rows.Cast<RepoTreeRow>().Single(entry => entry.Name == name);
        viewModel.SelectedRow = row;
        await WaitUntilAsync(() => !viewModel.IsContentsLoading);
        return row;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        Assert.True(condition(), "The condition was not true before the timeout.");
    }

    private sealed class ReadCall(string oid, long size, int maxBytes, CancellationToken token)
    {
        public string Oid { get; } = oid;

        public long Size { get; } = size;

        public int MaxBytes { get; } = maxBytes;

        public CancellationToken Token { get; } = token;

        public TaskCompletionSource<BlobContent> Source { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class TestDependencies
    {
        public InlineUiDispatcher Ui { get; } = new();

        public SyntaxService Syntax => _syntax ??= new SyntaxService(Ui, HighlightFixture.CreateLoader(_ => { }), _ => { });

        public DiffDisplayViewModel Diff { get; } = new();

        public int Optimizes { get; private set; }

        private SyntaxService? _syntax;

        public RepoBrowserDependencies Create() => new(Ui, Syntax, Diff, OptimizeAsync);

        private Task OptimizeAsync()
        {
            Optimizes++;
            return Task.CompletedTask;
        }
    }

    private sealed class Host : IRepoBrowserHost
    {
        public event Action? RefsChanged;

        public event Action? Closed;

        public bool HasSubscribers => RefsChanged is not null || Closed is not null;
    }

    private sealed class Browser(RepoBrowserViewModel viewModel, Host host) : IAsyncDisposable
    {
        public RepoBrowserViewModel ViewModel { get; } = viewModel;

        public Host Host { get; } = host;

        public ValueTask DisposeAsync()
        {
            ViewModel.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
