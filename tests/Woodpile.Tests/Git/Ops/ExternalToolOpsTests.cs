using Woodpile.Git.Ops;
using Woodpile.Platform.Shell;
using Woodpile.Platform.Tools;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class ExternalToolOpsTests : IDisposable
{
    private readonly string _tempParent = Directory.CreateTempSubdirectory("woodpile-tooltest-").FullName;
    private readonly FakeLauncher _launcher = new();
    private readonly ExternalToolChoice _tool = new(ExternalToolCatalog.CustomId, "fake-tool", "$LOCAL $REMOTE");

    public void Dispose() => TestDirectory.Delete(_tempParent);

    private ExternalToolOps CreateOps(TempRepo repo) =>
        new(repo.Runner, _launcher, new FakeEnvironment(), new FakeFiles(), _tempParent);

    private static string Read(string path) => File.ReadAllText(path);

    [Fact]
    public async Task DiffAsync_Unstaged_ComparesIndexWithTheWorkingFile()
    {
        using var repo = new TempRepo();
        repo.WriteFile("dir/file.txt", "committed");
        repo.Commit("Base");
        repo.WriteFile("dir/file.txt", "staged");
        repo.Run("add", "dir/file.txt");
        repo.WriteFile("dir/file.txt", "working");
        _launcher.OnRun = arguments =>
        {
            Assert.Equal("staged", Read(arguments[0]));
            Assert.Equal(Path.Combine(repo.RepoPath, "dir", "file.txt"), arguments[1]);
            Assert.True(new FileInfo(arguments[0]).IsReadOnly);
        };

        var exit = await CreateOps(repo).DiffAsync(repo.RepoPath, _tool, ExternalDiffRequest.Working("dir/file.txt", null, staged: false), TestContext.Current.CancellationToken);

        Assert.Equal(0, exit);
        Assert.Equal(1, _launcher.Calls);
        Assert.Equal("working", Read(Path.Combine(repo.RepoPath, "dir", "file.txt")));
    }

    [Fact]
    public async Task DiffAsync_Staged_ComparesHeadWithTheIndex()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "committed");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "staged");
        repo.Run("add", "file.txt");
        repo.WriteFile("file.txt", "working");
        _launcher.OnRun = arguments =>
        {
            Assert.Equal("committed", Read(arguments[0]));
            Assert.Equal("staged", Read(arguments[1]));
        };

        await CreateOps(repo).DiffAsync(repo.RepoPath, _tool, ExternalDiffRequest.Working("file.txt", null, staged: true), TestContext.Current.CancellationToken);

        Assert.Equal(1, _launcher.Calls);
    }

    [Fact]
    public async Task DiffAsync_StagedRename_ReadsTheOldNameFromHead()
    {
        using var repo = new TempRepo();
        repo.WriteFile("old.txt", "content");
        repo.Commit("Base");
        repo.Run("mv", "old.txt", "new.txt");
        _launcher.OnRun = arguments =>
        {
            Assert.Equal("content", Read(arguments[0]));
            Assert.Equal("content", Read(arguments[1]));
        };

        await CreateOps(repo).DiffAsync(repo.RepoPath, _tool, ExternalDiffRequest.Working("new.txt", "old.txt", staged: true), TestContext.Current.CancellationToken);

        Assert.Equal(1, _launcher.Calls);
    }

    [Fact]
    public async Task DiffAsync_UntrackedFile_UsesAnEmptyLocalSide()
    {
        using var repo = new TempRepo();
        repo.WriteFile("base.txt", "base");
        repo.Commit("Base");
        repo.WriteFile("new.txt", "fresh");
        _launcher.OnRun = arguments =>
        {
            Assert.Equal(string.Empty, Read(arguments[0]));
            Assert.Equal("fresh", Read(arguments[1]));
        };

        await CreateOps(repo).DiffAsync(repo.RepoPath, _tool, ExternalDiffRequest.Working("new.txt", null, staged: false), TestContext.Current.CancellationToken);

        Assert.Equal(1, _launcher.Calls);
    }

    [Fact]
    public async Task DiffAsync_DeletedWorkingFile_UsesAnEmptyRemoteSide()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base");
        File.Delete(Path.Combine(repo.RepoPath, "file.txt"));
        _launcher.OnRun = arguments =>
        {
            Assert.Equal("content", Read(arguments[0]));
            Assert.Equal(string.Empty, Read(arguments[1]));
        };

        await CreateOps(repo).DiffAsync(repo.RepoPath, _tool, ExternalDiffRequest.Working("file.txt", null, staged: false), TestContext.Current.CancellationToken);

        Assert.Equal(1, _launcher.Calls);
    }

    [Fact]
    public async Task DiffAsync_Commit_ComparesTheParentWithTheCommit_AndKeepsBinaryBytes()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a b.txt", "one");
        repo.Commit("First");
        var bytes = new byte[] { 0, 1, 2, 0xff, 0xfe, 0 };
        File.WriteAllBytes(Path.Combine(repo.RepoPath, "a b.txt"), bytes);
        repo.Commit("Second");
        var indexBefore = repo.Run("ls-files", "--stage").StandardOutput;
        var sha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        _launcher.OnRun = arguments =>
        {
            Assert.Equal("one", Read(arguments[0]));
            Assert.Equal(bytes, File.ReadAllBytes(arguments[1]));
        };

        await CreateOps(repo).DiffAsync(repo.RepoPath, _tool, ExternalDiffRequest.Commit("a b.txt", null, sha), TestContext.Current.CancellationToken);

        Assert.Equal(1, _launcher.Calls);
        Assert.Equal(indexBefore, repo.Run("ls-files", "--stage").StandardOutput);
        Assert.Empty(repo.Run("status", "--porcelain").StandardOutput);
    }

    [Fact]
    public async Task DiffAsync_RootCommit_UsesAnEmptyLocalSide()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "first");
        repo.Commit("Root");
        var sha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        _launcher.OnRun = arguments =>
        {
            Assert.Equal(string.Empty, Read(arguments[0]));
            Assert.Equal("first", Read(arguments[1]));
        };

        await CreateOps(repo).DiffAsync(repo.RepoPath, _tool, ExternalDiffRequest.Commit("file.txt", null, sha), TestContext.Current.CancellationToken);

        Assert.Equal(1, _launcher.Calls);
    }

    [Fact]
    public async Task DiffAsync_Comparison_UsesBothRevisions()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "v1");
        repo.Commit("One");
        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("file.txt", "v2");
        repo.Commit("Two");
        repo.WriteFile("file.txt", "v3");
        repo.Commit("Three");
        var last = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        _launcher.OnRun = arguments =>
        {
            Assert.Equal("v1", Read(arguments[0]));
            Assert.Equal("v3", Read(arguments[1]));
        };

        await CreateOps(repo).DiffAsync(repo.RepoPath, _tool, ExternalDiffRequest.Comparison("file.txt", null, first, last), TestContext.Current.CancellationToken);

        Assert.Equal(1, _launcher.Calls);
    }

    [Fact]
    public async Task DiffAsync_ToolRunsLongEnough_RemovesTheTempFiles()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "changed");
        _launcher.Delay = TimeSpan.FromMilliseconds(2200);

        await CreateOps(repo).DiffAsync(repo.RepoPath, _tool, ExternalDiffRequest.Working("file.txt", null, staged: false), TestContext.Current.CancellationToken);

        Assert.Empty(Directory.EnumerateFileSystemEntries(_tempParent));
    }

    [Fact]
    public async Task DiffAsync_ToolReturnsAtOnce_KeepsTheTempFilesForALaterRead()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "changed");

        await CreateOps(repo).DiffAsync(repo.RepoPath, _tool, ExternalDiffRequest.Working("file.txt", null, staged: false), TestContext.Current.CancellationToken);

        Assert.Single(Directory.EnumerateDirectories(_tempParent));
    }

    [Fact]
    public async Task DiffAsync_NoToolSet_ThrowsWithoutStartingAnything()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CreateOps(repo).DiffAsync(repo.RepoPath, ExternalToolChoice.None, ExternalDiffRequest.Working("file.txt", null, staged: false), TestContext.Current.CancellationToken));

        Assert.Equal(0, _launcher.Calls);
    }

    [Fact]
    public async Task MergeAsync_ToolResolvesTheFile_ReportsChangedWithoutMarkers()
    {
        using var repo = new TempRepo();
        MergeSequencerTestHelpers.CreateConflictingCommit(repo, "feature");
        await new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "feature", cancellationToken: TestContext.Current.CancellationToken);
        var merged = Path.Combine(repo.RepoPath, "file.txt");
        var tool = new ExternalToolChoice(ExternalToolCatalog.CustomId, "fake-tool", "$BASE $LOCAL $REMOTE $MERGED");
        _launcher.OnRun = arguments =>
        {
            Assert.Equal("base", Read(arguments[0]));
            Assert.Equal("main", Read(arguments[1]));
            Assert.Equal("feature", Read(arguments[2]));
            Assert.Equal(merged, arguments[3]);
            File.WriteAllText(arguments[3], "main and feature");
        };

        var result = await CreateOps(repo).MergeAsync(repo.RepoPath, tool, "file.txt", TestContext.Current.CancellationToken);

        Assert.True(result.CanMarkResolved);
        Assert.Equal("main and feature", Read(merged));
    }

    [Fact]
    public async Task MergeAsync_ToolLeavesTheFileAlone_CannotMarkResolved()
    {
        using var repo = new TempRepo();
        MergeSequencerTestHelpers.CreateConflictingCommit(repo, "feature");
        await new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "feature", cancellationToken: TestContext.Current.CancellationToken);
        var before = Read(Path.Combine(repo.RepoPath, "file.txt"));
        var tool = new ExternalToolChoice(ExternalToolCatalog.CustomId, "fake-tool", "$MERGED");

        var result = await CreateOps(repo).MergeAsync(repo.RepoPath, tool, "file.txt", TestContext.Current.CancellationToken);

        Assert.False(result.FileChanged);
        Assert.True(result.HasConflictMarkers);
        Assert.False(result.CanMarkResolved);
        Assert.Equal(before, Read(Path.Combine(repo.RepoPath, "file.txt")));
    }

    [Fact]
    public async Task MergeAsync_ToolFailsAfterEditing_CannotMarkResolvedAndKeepsTheFile()
    {
        using var repo = new TempRepo();
        MergeSequencerTestHelpers.CreateConflictingCommit(repo, "feature");
        await new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "feature", cancellationToken: TestContext.Current.CancellationToken);
        var tool = new ExternalToolChoice(ExternalToolCatalog.CustomId, "fake-tool", "$MERGED");
        _launcher.ExitCode = 3;
        _launcher.OnRun = arguments => File.WriteAllText(arguments[0], "partial work");

        var result = await CreateOps(repo).MergeAsync(repo.RepoPath, tool, "file.txt", TestContext.Current.CancellationToken);

        Assert.Equal(3, result.ExitCode);
        Assert.False(result.CanMarkResolved);
        Assert.Equal("partial work", Read(Path.Combine(repo.RepoPath, "file.txt")));
    }

    [Fact]
    public async Task MergeAsync_FileDeletedByOneSide_GivesAnEmptyFileForThatSide()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.Branch("feature");
        repo.Checkout("feature");
        File.Delete(Path.Combine(repo.RepoPath, "file.txt"));
        repo.Commit("Delete");
        repo.Checkout("main");
        repo.WriteFile("file.txt", "main edit");
        repo.Commit("Edit");
        await new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "feature", cancellationToken: TestContext.Current.CancellationToken);
        var tool = new ExternalToolChoice(ExternalToolCatalog.CustomId, "fake-tool", "$BASE $LOCAL $REMOTE");
        _launcher.OnRun = arguments =>
        {
            Assert.Equal("base", Read(arguments[0]));
            Assert.Equal("main edit", Read(arguments[1]));
            Assert.Equal(string.Empty, Read(arguments[2]));
        };

        await CreateOps(repo).MergeAsync(repo.RepoPath, tool, "file.txt", TestContext.Current.CancellationToken);

        Assert.Equal(1, _launcher.Calls);
    }

    private sealed class FakeLauncher : IExternalToolLauncher
    {
        public int Calls { get; private set; }

        public int ExitCode { get; set; }

        public TimeSpan Delay { get; set; }

        public Action<IReadOnlyList<string>>? OnRun { get; set; }

        public async Task<int> RunAsync(
            string program,
            IReadOnlyList<string> arguments,
            string workingDirectory,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            OnRun?.Invoke(arguments);
            if (Delay > TimeSpan.Zero)
            {
                await Task.Delay(Delay, cancellationToken);
            }

            return ExitCode;
        }
    }

    private sealed class FakeFiles : IFileSystem
    {
        public bool FileExists(string path) => Path.GetFileNameWithoutExtension(path) == "fake-tool";

        public bool DirectoryExists(string path) => false;
    }

    private sealed class FakeEnvironment : IEnvironment
    {
        public bool IsWindows => OperatingSystem.IsWindows();

        public bool IsLinux => OperatingSystem.IsLinux();

        public bool IsMacOS => OperatingSystem.IsMacOS();

        public string? GetEnvironmentVariable(string name) => null;

        public IReadOnlyList<string> GetPathDirectories() => [Path.GetTempPath()];
    }
}
