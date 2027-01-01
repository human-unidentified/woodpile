using System.Diagnostics;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Git.Search;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Parsing;

[Trait("Category", "Integration")]
public sealed class LogOutputArgsTests
{
    private const string CyrillicPath = "файл.txt";
    private const string Message = "Привет мир\n\nТело коммита";
    private const string Subject = "Привет мир";

    private static async Task<(string Sha, string Message)> PrepareSignedRepoAsync(TempRepo repo)
    {
        repo.WriteFile(CyrillicPath, "привет\n");
        repo.Commit(Message);
        var sha = await ReplaceHeadWithFakeSignedCommitAsync(repo);
        repo.Run("config", "log.showSignature", "true");
        repo.Run("config", "i18n.logOutputEncoding", "KOI8-R");
        return (sha, Message);
    }

    private static async Task<string> ReplaceHeadWithFakeSignedCommitAsync(TempRepo repo)
    {
        var raw = repo.Run("cat-file", "commit", "HEAD").StandardOutput;
        var separator = raw.IndexOf("\n\n", StringComparison.Ordinal);
        Assert.True(separator >= 0);
        var signed = raw[..separator]
            + "\ngpgsig -----BEGIN PGP SIGNATURE-----\n \n AAAA\n -----END PGP SIGNATURE-----"
            + raw[separator..];
        var result = await repo.Runner.RunAsync(
            repo.RepoPath,
            ["hash-object", "-t", "commit", "-w", "--stdin"],
            new GitOptions { StandardInput = signed });
        var sha = result.StandardOutput.Trim();
        repo.Run("update-ref", "refs/heads/main", sha);
        return sha;
    }

    [Fact]
    public async Task LogParser_ReadHistory_WithShowSignatureAndEncoding_ParsesCommit()
    {
        using var repo = new TempRepo();
        var (sha, _) = await PrepareSignedRepoAsync(repo);
        var parser = new LogParser(repo.Runner);
        var commits = new List<Commit>();
        await foreach (var commit in parser.ReadHistoryAsync(repo.RepoPath, HistoryScope.AllBranches, TestContext.Current.CancellationToken))
        {
            commits.Add(commit);
        }

        var parsed = Assert.Single(commits);
        Assert.Equal(sha, parsed.Sha);
        Assert.Equal(Subject, parsed.Subject);
        Assert.Equal("Woodpile Test", parsed.AuthorName);
    }

    [Fact]
    public async Task LogParser_ReadBodyAndFileHistory_WithShowSignatureAndEncoding_ReturnsText()
    {
        using var repo = new TempRepo();
        var (sha, message) = await PrepareSignedRepoAsync(repo);
        var parser = new LogParser(repo.Runner);

        var body = await parser.ReadBodyAsync(repo.RepoPath, sha, TestContext.Current.CancellationToken);
        Assert.Equal(message, body.Replace("\r\n", "\n"));

        var fileCommits = new List<Commit>();
        await foreach (var entry in parser.ReadFileHistoryAsync(repo.RepoPath, CyrillicPath, TestContext.Current.CancellationToken))
        {
            fileCommits.Add(entry.Commit);
        }

        var fileCommit = Assert.Single(fileCommits);
        Assert.Equal(sha, fileCommit.Sha);
        Assert.Equal(Subject, fileCommit.Subject);
    }

    [Fact]
    public async Task PathIndexBuilder_WithShowSignatureAndEncoding_IndexesCommit()
    {
        using var repo = new TempRepo();
        var (sha, _) = await PrepareSignedRepoAsync(repo);
        var index = new PathIndex();

        await new PathIndexBuilder(repo.Runner, ProcessPriorityClass.Normal).BuildAsync(repo.RepoPath, index, cachePath: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(index.IsComplete);
        Assert.Equal(1, index.CommitCount);
        Assert.True(index.ContainsCommit(sha));
        Assert.Equal([sha], index.Search("файл", cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task DiffParser_WithShowSignatureAndEncoding_ReadsCommitChanges()
    {
        using var repo = new TempRepo();
        var (sha, _) = await PrepareSignedRepoAsync(repo);
        var parser = new DiffParser(repo.Runner);

        var changes = await parser.ReadCommitFileChangesAsync(repo.RepoPath, sha, TestContext.Current.CancellationToken);
        var change = Assert.Single(changes);
        Assert.Equal(CyrillicPath, change.Path);
        Assert.Equal(FileChangeStatus.Added, change.Status);

        var files = await parser.ReadCommitDiffAsync(repo.RepoPath, sha, cancellationToken: TestContext.Current.CancellationToken);
        var file = Assert.Single(files);
        Assert.Equal(CyrillicPath, file.NewPath);
        Assert.NotEmpty(file.Hunks);
    }

    [Fact]
    public async Task Ops_ReadMessagesAndInitialActivity_WithShowSignatureAndEncoding()
    {
        using var repo = new TempRepo();
        var (sha, message) = await PrepareSignedRepoAsync(repo);

        var lastMessage = await repo.ReadHeadMessageAsync();
        Assert.Equal(message, lastMessage.Replace("\r\n", "\n"));

        var backup = await new RewriteOps(repo.Runner).CreateBackupAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(sha, backup.Sha);
        Assert.Equal(Subject, backup.Subject);

        var activity = await new WorktreeOps(repo.Runner).GetInitialActivityAsync(repo.RepoPath, [], TestContext.Current.CancellationToken);
        Assert.NotNull(activity);
    }
}
