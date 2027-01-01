using System.Text;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.RemoteTestHelpers;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class MergeCommitEncodingTests
{
    private const string Branch = "\u0444\u0438\u0447\u0430";
    private const string Override = "i18n.commitEncoding=UTF-8";

    // "Pri" in cp1251.
    private static readonly byte[] Raw = [0xCF, 0xF0, 0xE8];

    [Theory]
    [InlineData(MergeMode.Default)]
    [InlineData(MergeMode.NoFastForward)]
    public async Task Merge_NonAsciiBranchName_IsStoredAsUtf8(MergeMode mode)
    {
        using var repo = Diverged(conflict: false);

        await new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, Branch, mode, cancellationToken: TestContext.Current.CancellationToken);

        AssertUtf8(repo, $"Merge branch '{Branch}'\n");
    }

    [Fact]
    public async Task Merge_AsciiBranchName_KeepsTheCommitEncodingHeader()
    {
        using var repo = Diverged(conflict: false);
        repo.Run("branch", "-m", Branch, "feature");

        await new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "feature", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains("\nencoding windows-1251\n", ReadCommit(repo));
    }

    [Theory]
    [InlineData("merge.ff")]
    [InlineData("pull.ff")]
    [InlineData("branch.main.mergeOptions")]
    public async Task MergeWithACommitList_ThatCannotFastForward_RunsAsConfiguredAndKeepsTheSubject(string setting)
    {
        using var repo = Diverged(conflict: false, legacy: true);
        repo.Run("branch", "-m", Branch, "feature");
        if (setting == "branch.main.mergeOptions")
        {
            repo.Run("config", setting, "--log");
        }
        else
        {
            repo.Run("config", setting, "false");
            repo.Run("config", "merge.log", "true");
            repo.Run("reset", "--hard", "--quiet", "HEAD~1");
        }

        var log = new MemoryCommandLog();
        var runner = new GitRunner(repo.Runner.ExecutablePath, log);
        if (setting == "pull.ff")
        {
            repo.Run("config", "branch.main.remote", ".");
            repo.Run("config", "branch.main.merge", "refs/heads/feature");
            await new RemoteOps(runner).PullWithOptionsAsync(repo.RepoPath, new PullOptions(), cancellationToken: TestContext.Current.CancellationToken);
        }
        else
        {
            await new MergeOps(runner).MergeAsync(repo.RepoPath, "feature", cancellationToken: TestContext.Current.CancellationToken);
        }

        Assert.DoesNotContain(log.Entries, entry => entry.Arguments.Contains(Override));
        var bytes = ReadCommitBytes(repo);
        Assert.Contains("\nencoding windows-1251\n", Encoding.Latin1.GetString(bytes));
        Assert.True(bytes.AsSpan().IndexOf(Raw) >= 0);
    }

    [Theory]
    [InlineData("merge.log")]
    [InlineData("branch.main.mergeOptions")]
    public async Task MergeWithACommitList_NonAsciiBranchName_RunsAsConfigured(string setting)
    {
        using var repo = Diverged(conflict: false, legacy: true);
        repo.Run("config", setting, setting == "merge.log" ? "true" : "--log");
        var log = new MemoryCommandLog();

        await new MergeOps(new GitRunner(repo.Runner.ExecutablePath, log)).MergeAsync(repo.RepoPath, Branch, cancellationToken: TestContext.Current.CancellationToken);

        Assert.DoesNotContain(log.Entries, entry => entry.Arguments.Contains(Override));
        Assert.True(ReadCommitBytes(repo).AsSpan().IndexOf(Raw) >= 0);
    }

    [Fact]
    public async Task ContinueMerge_NonAsciiPreparedMessage_IsStoredAsUtf8()
    {
        using var repo = Diverged(conflict: true);
        var operations = new MergeOps(repo.Runner);
        await operations.MergeAsync(repo.RepoPath, Branch, cancellationToken: TestContext.Current.CancellationToken);
        Resolve(repo);

        await operations.ContinueAsync(repo.RepoPath, RepoState.Merging, cancellationToken: TestContext.Current.CancellationToken);

        AssertUtf8(repo, $"Merge branch '{Branch}'\n");
    }

    [Theory]
    [InlineData('#', false)]
    [InlineData('#', true)]
    [InlineData(';', false)]
    public async Task ContinueMerge_Cp1251PreparedMessage_KeepsTheBytes(char comment, bool keptInTheBox)
    {
        using var repo = Diverged(conflict: true);
        repo.Run("config", "core.commentChar", comment.ToString());
        Start(repo, "merge", "--no-edit", Branch);
        var gitDir = Path.Combine(repo.RepoPath, ".git");
        File.WriteAllBytes(
            Path.Combine(gitDir, "MERGE_MSG"),
            [.. Raw, .. Encoding.ASCII.GetBytes($"\n{comment} Conflicts:\n{comment}\tfile.txt\n")]);
        Resolve(repo);
        var shown = keptInTheBox ? await MergeOps.ReadPendingMessageAsync(gitDir, TestContext.Current.CancellationToken) : null;

        await new MergeOps(repo.Runner).ContinueAsync(repo.RepoPath, RepoState.Merging, message: shown, cancellationToken: TestContext.Current.CancellationToken);

        var bytes = ReadCommitBytes(repo);
        Assert.Contains("\nencoding windows-1251\n", Encoding.Latin1.GetString(bytes));
        Assert.Equal([.. Raw, (byte)'\n'], bytes[(bytes.AsSpan().IndexOf("\n\n"u8) + 2)..]);
    }

    [Theory]
    [InlineData("#", null)]
    [InlineData("#", "strip")]
    [InlineData("#", "default")]
    [InlineData(";", null)]
    [InlineData("//", null)]
    public async Task ContinueMerge_DefaultCleanup_GivesTheMessageOfGitMergeContinue(string comment, string? cleanup)
    {
        using var repo = Diverged(conflict: true);
        Configure(repo, comment, cleanup);

        var (actual, expected) = await ContinueBothWaysAsync(repo, "merge", "--continue");

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("#", "whitespace")]
    [InlineData("#", "scissors")]
    [InlineData("#", "verbatim")]
    [InlineData("auto", null)]
    public async Task ContinueMerge_OtherCleanup_GivesTheMessageOfCommitNoEdit(string comment, string? cleanup)
    {
        using var repo = Diverged(conflict: true);
        Configure(repo, comment, cleanup);

        var (actual, expected) = await ContinueBothWaysAsync(repo, "commit", "--no-edit");

        Assert.Equal(expected, actual);
    }

    [Fact]
    public async Task ContinueMerge_WithoutCommitEncoding_GivesTheMessageOfCommitNoEdit()
    {
        using var repo = Diverged(conflict: true);
        repo.Run("config", "--unset", "i18n.commitEncoding");

        var (actual, expected) = await ContinueBothWaysAsync(repo, "commit", "--no-edit");

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Pull_NonAsciiBranchName_IsStoredAsUtf8(bool withOptions)
    {
        using var repo = Diverged(conflict: false);
        repo.Run("config", "branch.main.remote", ".");
        repo.Run("config", "branch.main.merge", "refs/heads/" + Branch);
        var operations = new RemoteOps(repo.Runner);

        if (withOptions)
        {
            await operations.PullWithOptionsAsync(repo.RepoPath, new PullOptions(".", Branch), cancellationToken: TestContext.Current.CancellationToken);
        }
        else
        {
            await operations.PullWithOptionsAsync(repo.RepoPath, new PullOptions(), cancellationToken: TestContext.Current.CancellationToken);
        }

        AssertUtf8(repo, $"Merge branch '{Branch}'\n");
    }

    [Fact]
    public async Task Pull_AsciiNames_RunsAsConfigured()
    {
        using var repo = new TempRepo();
        using var other = new TempRepo();
        var bare = CreateBareRemote();
        try
        {
            SeedRemote(repo, other, bare);
            other.Run("commit", "--quiet", "--allow-empty", "-m", "remote");
            other.Run("push", "--quiet", "origin", "main");
            repo.Run("commit", "--quiet", "--allow-empty", "-m", "local");
            repo.Run("config", "i18n.commitEncoding", "windows-1251");
            var log = new MemoryCommandLog();

            await new RemoteOps(new GitRunner(repo.Runner.ExecutablePath, log)).PullWithOptionsAsync(repo.RepoPath, new PullOptions(), cancellationToken: TestContext.Current.CancellationToken);

            Assert.DoesNotContain(log.Entries, entry => entry.Arguments.Contains(Override));
        }
        finally
        {
            DeleteDirectory(bare);
        }
    }

    // "main" is checked out. main and Branch change the same file when conflict is true.
    private static TempRepo Diverged(bool conflict, bool legacy = false) =>
        SharedStart.Create($"{nameof(MergeCommitEncodingTests)} {conflict} {legacy}", repo => CreateDiverged(repo, conflict, legacy));

    private static void CreateDiverged(TempRepo repo, bool conflict, bool legacy)
    {
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.Run("checkout", "--quiet", "-b", Branch);
        repo.WriteFile("file.txt", "feature");
        repo.Run("add", "-A");
        if (legacy)
        {
            File.WriteAllBytes(Path.Combine(repo.RepoPath, ".git", "raw-message"), Raw);
            repo.Run("-c", "i18n.commitEncoding=windows-1251", "commit", "--quiet", "-F", ".git/raw-message");
        }
        else
        {
            repo.Commit("feature");
        }

        repo.Checkout("main");
        repo.WriteFile(conflict ? "file.txt" : "main.txt", "main");
        repo.Commit("Main");
        repo.Run("config", "i18n.commitEncoding", "windows-1251");
    }

    private static void Configure(TempRepo repo, string comment, string? cleanup)
    {
        repo.Run("config", "core.commentChar", comment);
        if (cleanup is not null)
        {
            repo.Run("config", "commit.cleanup", cleanup);
        }
    }

    // Ends the same merge with Woodpile and then with the git command.
    private static async Task<(string Actual, string Expected)> ContinueBothWaysAsync(TempRepo repo, params string[] command)
    {
        string[] merge = ["merge", "--no-edit", "-m", "Title\n\n#123 real line", Branch];
        Start(repo, merge);
        Resolve(repo);
        await new MergeOps(repo.Runner).ContinueAsync(repo.RepoPath, RepoState.Merging);
        var actual = ReadMessage(repo);

        repo.Run("reset", "--quiet", "--hard", "HEAD~1");
        Start(repo, merge);
        Resolve(repo);
        await repo.Runner.RunAsync(
            repo.RepoPath,
            command,
            new GitOptions { AdditionalEnvironment = new Dictionary<string, string> { ["GIT_EDITOR"] = "true" } });
        return (actual, ReadMessage(repo));
    }

    private static void Start(TempRepo repo, params string[] arguments) =>
        repo.Runner.RunAsync(repo.RepoPath, arguments, new GitOptions { ThrowOnError = false }).GetAwaiter().GetResult();

    private static void Resolve(TempRepo repo)
    {
        repo.WriteFile("file.txt", "resolved");
        repo.Run("add", "file.txt");
    }

    private static byte[] ReadCommitBytes(TempRepo repo)
    {
        using var stream = new MemoryStream();
        repo.Runner.RunToStreamAsync(repo.RepoPath, ["cat-file", "commit", "HEAD"], stream).GetAwaiter().GetResult();
        return stream.ToArray();
    }

    private static string ReadCommit(TempRepo repo) => Encoding.UTF8.GetString(ReadCommitBytes(repo));

    private static string ReadMessage(TempRepo repo)
    {
        var commit = ReadCommit(repo);
        return commit[(commit.IndexOf("\n\n", StringComparison.Ordinal) + 2)..];
    }

    private static void AssertUtf8(TempRepo repo, string message)
    {
        Assert.DoesNotContain("\nencoding ", ReadCommit(repo));
        Assert.Equal(message, ReadMessage(repo));
    }
}
