using Woodpile.Core.Git;
using Woodpile.Core.Model;
using Woodpile.Core.Parsing;
using Woodpile.Core.Tests.Fixtures;

namespace Woodpile.Core.Tests.Parsing;

public sealed class LogParserTests
{
    private static async Task<List<Commit>> ReadAllAsync(TempRepo repo)
    {
        var parser = new LogParser(repo.Runner);
        var commits = new List<Commit>();
        await foreach (var commit in parser.ReadHistoryAsync(repo.RepoPath, HistoryScope.AllBranches))
        {
            commits.Add(commit);
        }

        return commits;
    }

    [Fact]
    public async Task ReadHistoryAsync_EmptyRepository_ReturnsNoCommits()
    {
        using var repo = new TempRepo();

        var commits = await ReadAllAsync(repo);

        Assert.Empty(commits);
    }

    [Fact]
    public async Task ReadHistoryAsync_MergeCommit_HasTwoParents()
    {
        using var repo = new TempRepo();
        repo.WriteFile("base.txt", "base");
        repo.Commit("Base commit");
        repo.Branch("feature");
        repo.Checkout("feature");
        repo.WriteFile("feature.txt", "feature");
        repo.Commit("Feature commit");
        repo.Checkout("main");
        repo.WriteFile("main.txt", "main");
        repo.Commit("Main commit");
        repo.Run("merge", "--no-ff", "--quiet", "feature", "-m", "Merge feature");

        var commits = await ReadAllAsync(repo);

        var merge = Assert.Single(commits, c => c.Subject == "Merge feature");
        Assert.Equal(2, merge.Parents.Count);
        Assert.Equal(40, merge.Sha.Length);
        Assert.Equal("woodpile@example.invalid", merge.AuthorEmail);
        Assert.Equal("Woodpile Test", merge.AuthorName);
    }

    [Fact]
    public async Task ReadBodyAsync_ReturnsMultilineBody()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Title line\nBody line one\nBody line two");
        var parser = new LogParser(repo.Runner);
        var head = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

        var body = await parser.ReadBodyAsync(repo.RepoPath, head);

        Assert.Contains("Title line", body);
        Assert.Contains("Body line one", body);
        Assert.Contains("Body line two", body);
        Assert.Contains('\n', body);
    }

    [Fact]
    public async Task ReadHistoryAsync_HandlesCyrillicSubjectAndAuthor()
    {
        using var repo = new TempRepo();
        repo.WriteFile("файл.txt", "привет");
        repo.Commit("Первый коммит: проверка кириллицы");

        var commits = await ReadAllAsync(repo);

        var commit = Assert.Single(commits);
        Assert.Equal("Первый коммит: проверка кириллицы", commit.Subject);
        Assert.NotEqual(default, commit.AuthorDate);
    }

    [Fact]
    public async Task ReadFileHistoryAsync_ReturnsPathsForSpacesAndCyrillicRename()
    {
        using var repo = new TempRepo();
        repo.WriteFile("старый файл.txt", "one\ntwo\nthree\nfour\nfive\n");
        repo.Commit("Add old");
        repo.Run("mv", "старый файл.txt", "новый файл.txt");
        repo.WriteFile("новый файл.txt", "one\ntwo\nthree\nfour\nchanged\n");
        repo.Commit("Rename and edit");
        var parser = new LogParser(repo.Runner);

        var entries = new List<FileHistoryCommit>();
        await foreach (var entry in parser.ReadFileHistoryAsync(repo.RepoPath, "новый файл.txt"))
        {
            entries.Add(entry);
        }

        Assert.Equal(["новый файл.txt", "старый файл.txt"], entries.Select(entry => entry.Path).ToArray());
    }

    [Fact]
    public void ParseCommit_RejectsMalformedRecord()
    {
        Assert.Throws<FormatException>(() => LogParser.ParseCommit("not-enough-fields"));
    }

    [Fact]
    public async Task ReadHistoryAsync_Worktree_UsesDateOrderWhenCommitGraphExists()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        repo.Run("commit-graph", "write", "--reachable");
        var worktreePath = Path.Combine(repo.RepoPath, ".worktrees", "feature");
        repo.Run("worktree", "add", "--quiet", "-b", "feature", worktreePath);
        var log = new MemoryGitLog();
        var parser = new LogParser(new GitRunner(repo.Runner.ExecutablePath, log));

        var commits = new List<Commit>();
        await foreach (var commit in parser.ReadHistoryAsync(worktreePath, HistoryScope.AllBranches))
        {
            commits.Add(commit);
        }

        Assert.NotEmpty(commits);
        var logEntry = Assert.Single(log.Entries, entry => entry.Arguments.Contains("log"));
        Assert.Contains("--date-order", logEntry.Arguments);
    }
}
