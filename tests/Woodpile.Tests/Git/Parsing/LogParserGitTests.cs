using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Git.Search;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Parsing;

[Trait("Category", "Integration")]
public sealed class LogParserGitTests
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
    public async Task ReadHistoryAsync_UpstreamIsDeleted_ReadsTheCurrentBranch()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        repo.Run("remote", "add", "origin", "https://example.invalid/repo.git");
        repo.Run("update-ref", "refs/remotes/origin/main", "HEAD");
        repo.Run("branch", "--quiet", "--set-upstream-to=origin/main");
        repo.Run("update-ref", "-d", "refs/remotes/origin/main");
        var refParser = new RefParser(repo.Runner);
        var refs = await refParser.ReadRefsAsync(repo.RepoPath, TestContext.Current.CancellationToken);
        var head = await refParser.ReadHeadAsync(repo.RepoPath, TestContext.Current.CancellationToken);
        Assert.Equal("refs/remotes/origin/main", Assert.Single(refs).UpstreamRef);

        var commits = new List<Commit>();
        await foreach (var commit in new LogParser(repo.Runner).ReadHistoryAsync(repo.RepoPath, HistoryScope.ForCurrentBranch(refs, head), TestContext.Current.CancellationToken))
        {
            commits.Add(commit);
        }

        Assert.Equal("Base commit", Assert.Single(commits).Subject);
    }

    [Fact]
    public async Task ReadBodyAsync_ReturnsMultilineBody()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Title line\nBody line one\nBody line two");
        var parser = new LogParser(repo.Runner);
        var head = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

        var body = await parser.ReadBodyAsync(repo.RepoPath, head, TestContext.Current.CancellationToken);

        Assert.Contains("Title line", body);
        Assert.Contains("Body line one", body);
        Assert.Contains("Body line two", body);
        Assert.Contains('\n', body);
    }

    [Fact]
    public async Task ReadHistoryAsync_HandlesCyrillicSubjectAndAuthor()
    {
        using var repo = new TempRepo();
        repo.WriteFile("╤Д╨░╨╣╨╗.txt", "╨┐╤А╨╕╨▓╨╡╤В");
        repo.Commit("╨Я╨╡╤А╨▓╤Л╨╣ ╨║╨╛╨╝╨╝╨╕╤В: ╨┐╤А╨╛╨▓╨╡╤А╨║╨░ ╨║╨╕╤А╨╕╨╗╨╗╨╕╤Ж╤Л");

        var commits = await ReadAllAsync(repo);

        var commit = Assert.Single(commits);
        Assert.Equal("╨Я╨╡╤А╨▓╤Л╨╣ ╨║╨╛╨╝╨╝╨╕╤В: ╨┐╤А╨╛╨▓╨╡╤А╨║╨░ ╨║╨╕╤А╨╕╨╗╨╗╨╕╤Ж╤Л", commit.Subject);
        Assert.NotEqual(default, commit.AuthorDate);
    }

    [Fact]
    public async Task ReadFileHistoryAsync_ReturnsPathsForSpacesAndCyrillicRename()
    {
        using var repo = new TempRepo();
        repo.WriteFile("╤Б╤В╨░╤А╤Л╨╣ ╤Д╨░╨╣╨╗.txt", "one\ntwo\nthree\nfour\nfive\n");
        repo.Commit("Add old");
        repo.Run("mv", "╤Б╤В╨░╤А╤Л╨╣ ╤Д╨░╨╣╨╗.txt", "╨╜╨╛╨▓╤Л╨╣ ╤Д╨░╨╣╨╗.txt");
        repo.WriteFile("╨╜╨╛╨▓╤Л╨╣ ╤Д╨░╨╣╨╗.txt", "one\ntwo\nthree\nfour\nchanged\n");
        repo.Commit("Rename and edit");
        var parser = new LogParser(repo.Runner);

        var entries = new List<FileHistoryCommit>();
        await foreach (var entry in parser.ReadFileHistoryAsync(repo.RepoPath, "╨╜╨╛╨▓╤Л╨╣ ╤Д╨░╨╣╨╗.txt", TestContext.Current.CancellationToken))
        {
            entries.Add(entry);
        }

        Assert.Equal(["╨╜╨╛╨▓╤Л╨╣ ╤Д╨░╨╣╨╗.txt", "╤Б╤В╨░╤А╤Л╨╣ ╤Д╨░╨╣╨╗.txt"], entries.Select(entry => entry.Path).ToArray());
    }

    [Fact]
    public async Task ReadHistoryAsync_CommitAfter2038_LoadsAndIndexesCommit()
    {
        using var repo = new TempRepo();
        repo.WriteFile("future.txt", "future");
        repo.Run("add", "-A");
        var environment = new Dictionary<string, string>
        {
            ["GIT_AUTHOR_DATE"] = "@4102444800 +0000",
            ["GIT_COMMITTER_DATE"] = "@4102444800 +0000",
        };
        var result = await repo.Runner.RunAsync(repo.RepoPath, ["commit", "--quiet", "-m", "Future commit"], new GitOptions { AdditionalEnvironment = environment }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(0, result.ExitCode);

        var commits = await ReadAllAsync(repo);

        var commit = Assert.Single(commits);
        Assert.Equal("Future commit", commit.Subject);
        Assert.Equal(new DateTimeOffset(2100, 1, 1, 0, 0, 0, TimeSpan.Zero), commit.AuthorDate);
        var index = new HistoryIndex();
        index.AddBatch(commits);
        Assert.Equal(commit.Sha, index.GetSha(0));
        Assert.Equal(commit.Sha, index.GetSha(index.IndexOfSha(commit.Sha)));
        Assert.Equal(new DateTimeOffset(2100, 1, 1, 0, 0, 0, TimeSpan.Zero), index.GetDate(0));
    }

    [Fact]
    public async Task ReadHistoryAsync_ChildWithOlderDate_ComesBeforeParent()
    {
        using var repo = new TempRepo();
        var environment = new Dictionary<string, string>
        {
            ["GIT_AUTHOR_DATE"] = "2026-01-02T10:00:00 +0000",
            ["GIT_COMMITTER_DATE"] = "2026-01-02T10:00:00 +0000",
        };
        var parent = await repo.Runner.RunAsync(repo.RepoPath, ["commit", "--quiet", "--allow-empty", "-m", "parent"], new GitOptions { AdditionalEnvironment = environment }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(0, parent.ExitCode);
        repo.Run("branch", "base");

        environment["GIT_AUTHOR_DATE"] = "2026-01-01T10:00:00 +0000";
        environment["GIT_COMMITTER_DATE"] = "2026-01-01T10:00:00 +0000";
        var child = await repo.Runner.RunAsync(repo.RepoPath, ["commit", "--quiet", "--allow-empty", "-m", "child"], new GitOptions { AdditionalEnvironment = environment }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(0, child.ExitCode);

        var commits = await ReadAllAsync(repo);

        Assert.Equal(["child", "parent"], commits.Select(commit => commit.Subject).ToArray());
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
        var log = new MemoryCommandLog();
        var parser = new LogParser(new GitRunner(repo.Runner.ExecutablePath, log));

        var commits = new List<Commit>();
        await foreach (var commit in parser.ReadHistoryAsync(worktreePath, HistoryScope.AllBranches, TestContext.Current.CancellationToken))
        {
            commits.Add(commit);
        }

        Assert.NotEmpty(commits);
        var logEntry = Assert.Single(log.Entries, entry => entry.Arguments.Contains("log"));
        Assert.Contains("--date-order", logEntry.Arguments);
    }
}
