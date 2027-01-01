using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Parsing;

[Trait("Category", "Integration")]
public sealed class StatusParserGitTests
{
    private const string Sha = "0123456789abcdef0123456789abcdef01234567";

    [Fact]
    public async Task ReadStatusAsync_ReportsRealWorkingTreeChanges()
    {
        using var repo = new TempRepo();
        repo.WriteFile("tracked.txt", "one");
        repo.Commit("Base commit");
        repo.WriteFile("tracked.txt", "two");
        repo.WriteFile("added.txt", "added");
        repo.Run("add", "added.txt");
        repo.WriteFile("новая папка/файл.txt", "untracked");

        var parser = new StatusParser(repo.Runner);
        var status = await parser.ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("main", status.Branch);
        Assert.Equal(RepoState.Clean, status.State);
        Assert.Contains(status.Changes, c => c.Path == "tracked.txt" && c.Status == FileChangeStatus.Modified && !c.IsStaged);
        Assert.Contains(status.Changes, c => c.Path == "added.txt" && c.Status == FileChangeStatus.Added && c.IsStaged);
        Assert.Contains(status.Changes, c => c.Path == "новая папка/" && c.Status == FileChangeStatus.Untracked);

        var untracked = await parser.ReadUntrackedFilesAsync(repo.RepoPath, "новая папка/", TestContext.Current.CancellationToken);
        Assert.Equal(["новая папка/файл.txt"], untracked);
    }

    [Theory]
    [InlineData("rebase-merge")]
    [InlineData("rebase-apply")]
    public async Task ReadStateAsync_RebaseWithMergeHead_ReportsRebasing(string rebaseDirectory)
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base commit");
        var gitDir = Path.Combine(repo.RepoPath, ".git");
        Directory.CreateDirectory(Path.Combine(gitDir, rebaseDirectory));
        File.WriteAllText(Path.Combine(gitDir, "MERGE_HEAD"), Sha + "\n");

        var parser = new StatusParser(repo.Runner);
        var state = await parser.ReadStateAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(RepoState.Rebasing, state);
    }

    [Fact]
    public async Task ReadStateAsync_MergeHeadOnly_ReportsMerging()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base commit");
        File.WriteAllText(Path.Combine(repo.RepoPath, ".git", "MERGE_HEAD"), Sha + "\n");

        var parser = new StatusParser(repo.Runner);
        var state = await parser.ReadStateAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(RepoState.Merging, state);
    }

    [Fact]
    public async Task ReadStatusAsync_WithGitDir_SkipsRevParse()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base commit");
        var log = new MemoryCommandLog();
        var runner = new GitRunner(repo.Runner.ExecutablePath, log);
        var parser = new StatusParser(runner);

        var status = await parser.ReadStatusAsync(repo.RepoPath, gitDir: Path.Combine(repo.RepoPath, ".git"), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("main", status.Branch);
        Assert.Equal(RepoState.Clean, status.State);
        var entry = Assert.Single(log.Entries);
        Assert.Contains("status", entry.Arguments);
        Assert.DoesNotContain("rev-parse", entry.Arguments);
    }

    [Fact]
    public async Task ReadStatusAsync_IgnoreDirtySubmodules_AddsArgument()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base commit");
        var log = new MemoryCommandLog();
        var runner = new GitRunner(repo.Runner.ExecutablePath, log);
        var parser = new StatusParser(runner);

        await parser.ReadStatusAsync(repo.RepoPath, ignoreDirtySubmodules: true, cancellationToken: TestContext.Current.CancellationToken);

        var ignoredEntry = log.Entries.Last(entry => entry.Arguments.Contains("status"));
        Assert.Contains("--ignore-submodules=dirty", ignoredEntry.Arguments);

        await parser.ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

        var defaultEntry = log.Entries.Last(entry => entry.Arguments.Contains("status"));
        Assert.DoesNotContain("--ignore-submodules=dirty", defaultEntry.Arguments);
    }
}
