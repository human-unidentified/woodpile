using Woodpile.Core.Tests.Fixtures;
using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;

namespace Woodpile.Core.Tests.Parsing;

public sealed class StatusParserTests
{
    private const string Sha = "0123456789abcdef0123456789abcdef01234567";

    [Fact]
    public void Parse_ParsesHeadersAndSimpleChanges()
    {
        var output = string.Join('\0',
            "# branch.oid " + Sha,
            "# branch.head main",
            "# branch.upstream origin/main",
            "# branch.ab +2 -5",
            "1 .M N... 100644 100644 100644 aaaa aaaa src/файл с пробелом.txt",
            "1 A. N... 000000 100644 100644 0000 bbbb added.cs");

        var status = StatusParser.Parse(output);

        Assert.Equal("main", status.Branch);
        Assert.Equal("origin/main", status.Upstream);
        Assert.Equal(2, status.Ahead);
        Assert.Equal(5, status.Behind);
        Assert.Equal(2, status.Changes.Count);

        var modified = status.Changes[0];
        Assert.Equal("src/файл с пробелом.txt", modified.Path);
        Assert.Equal(FileChangeStatus.Modified, modified.Status);
        Assert.False(modified.IsStaged);

        var added = status.Changes[1];
        Assert.Equal("added.cs", added.Path);
        Assert.Equal(FileChangeStatus.Added, added.Status);
        Assert.True(added.IsStaged);
    }

    [Fact]
    public void Parse_PartiallyStagedFile_ProducesStagedAndUnstagedChanges()
    {
        var output = string.Join('\0',
            "# branch.head main",
            "1 MM N... 100644 100644 100644 aaaa aaaa partial.cs");

        var status = StatusParser.Parse(output);

        Assert.Equal(2, status.Changes.Count);
        Assert.Contains(status.Changes, c => c.Path == "partial.cs" && c.IsStaged && c.Status == FileChangeStatus.Modified);
        Assert.Contains(status.Changes, c => c.Path == "partial.cs" && !c.IsStaged && c.Status == FileChangeStatus.Modified);
    }

    [Fact]
    public void Parse_RenameWithSpacesAndCyrillic_PreservesBothPaths()
    {
        var output = string.Join('\0',
            "# branch.head main",
            "2 R. N... 100644 100644 100644 aaaa bbbb R100 новый путь.txt",
            "старый путь.txt");

        var status = StatusParser.Parse(output);

        var change = Assert.Single(status.Changes);
        Assert.Equal("новый путь.txt", change.Path);
        Assert.Equal("старый путь.txt", change.OldPath);
        Assert.Equal(FileChangeStatus.Renamed, change.Status);
        Assert.True(change.IsStaged);
    }

    [Fact]
    public void Parse_UntrackedAndConflict()
    {
        var output = string.Join('\0',
            "# branch.head (detached)",
            "? новая папка/",
            "u UU N... 100644 100644 100644 100644 aaaa bbbb cccc conflict file.txt");

        var status = StatusParser.Parse(output, RepoState.Merging);

        Assert.Null(status.Branch);
        Assert.Equal(RepoState.Merging, status.State);
        Assert.Equal(2, status.Changes.Count);
        Assert.Contains(status.Changes, c => c.Path == "новая папка/" && c.Status == FileChangeStatus.Untracked && !c.IsStaged);
        Assert.Contains(status.Changes, c => c.Path == "conflict file.txt" && c.Status == FileChangeStatus.Unmerged);
    }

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
        var status = await parser.ReadStatusAsync(repo.RepoPath);

        Assert.Equal("main", status.Branch);
        Assert.Equal(RepoState.Clean, status.State);
        Assert.Contains(status.Changes, c => c.Path == "tracked.txt" && c.Status == FileChangeStatus.Modified && !c.IsStaged);
        Assert.Contains(status.Changes, c => c.Path == "added.txt" && c.Status == FileChangeStatus.Added && c.IsStaged);
        Assert.Contains(status.Changes, c => c.Path == "новая папка/" && c.Status == FileChangeStatus.Untracked);

        var untracked = await parser.ReadUntrackedFilesAsync(repo.RepoPath, "новая папка/");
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
        var state = await parser.ReadStateAsync(repo.RepoPath);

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
        var state = await parser.ReadStateAsync(repo.RepoPath);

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

        var status = await parser.ReadStatusAsync(repo.RepoPath, gitDir: Path.Combine(repo.RepoPath, ".git"));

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

        await parser.ReadStatusAsync(repo.RepoPath, ignoreDirtySubmodules: true);

        var ignoredEntry = log.Entries.Last(entry => entry.Arguments.Contains("status"));
        Assert.Contains("--ignore-submodules=dirty", ignoredEntry.Arguments);

        await parser.ReadStatusAsync(repo.RepoPath);

        var defaultEntry = log.Entries.Last(entry => entry.Arguments.Contains("status"));
        Assert.DoesNotContain("--ignore-submodules=dirty", defaultEntry.Arguments);
    }
}
