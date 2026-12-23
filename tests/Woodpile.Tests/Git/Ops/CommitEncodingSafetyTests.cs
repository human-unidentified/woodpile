using System.Text;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.RemoteTestHelpers;

namespace Woodpile.Tests.Git.Ops;

// With i18n.commitEncoding=windows-1251, every text must stay readable through its encoding header,
// or the operation must change nothing.
[Trait("Category", "Integration")]
public sealed class CommitEncodingSafetyTests
{
    private const string Cyrillic = "\u041F\u0440\u0438";
    private const string Han = "\u6F22";

    // Cyrillic in cp1251.
    private static readonly byte[] Raw = [0xCF, 0xF0, 0xE8];

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, null)]
    [InlineData(false, "windows-1251")]
    [InlineData(true, "windows-1251")]
    public async Task Continue_Cp1251StoppedAndAsciiLater_KeepsBothReadable(bool startedOutside, string? header)
    {
        using var repo = Diverged(conflict: true, x => CommitRaw(x, Raw, header));
        Commit(repo, "later");
        var operations = new MergeOps(repo.Runner);
        if (startedOutside)
        {
            Start(repo, "rebase", "main");
        }
        else
        {
            await operations.RebaseAsync(repo.RepoPath, "main");
        }

        Resolve(repo);
        await operations.ContinueAsync(repo.RepoPath, RepoState.Rebasing);

        AssertMessage(repo, "HEAD", "later");
        AssertMessage(repo, "HEAD~1", Cyrillic);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ContinueOrSkip_WithALongTodoList_Runs(bool skip)
    {
        using var repo = Diverged(conflict: true, x => Commit(x, "first"));
        var parent = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var stream = new StringBuilder();
        for (var i = 0; i < 900; i++)
        {
            stream.Append("commit refs/heads/feature\ncommitter t <t@t> 1700000000 +0000\ndata 2\nc\n")
                .Append(i == 0 ? "from " + parent + "\n" : string.Empty)
                .Append("M 100644 inline n").Append(i).Append("\ndata 1\nx\n");
        }

        await repo.Runner.RunAsync(
            repo.RepoPath, ["fast-import", "--quiet", "--force"], new GitOptions { StandardInput = stream.ToString() });
        repo.Run("reset", "--hard", "--quiet");
        var operations = new MergeOps(repo.Runner);
        await operations.RebaseAsync(repo.RepoPath, "main");

        if (skip)
        {
            await operations.SkipAsync(repo.RepoPath, RepoState.Rebasing);
        }
        else
        {
            Resolve(repo);
            await operations.ContinueAsync(repo.RepoPath, RepoState.Rebasing);
        }

        AssertMessage(repo, "HEAD", "c");
    }

    [Fact]
    public async Task Continue_ApplyBackend_KeepsTheCp1251Message()
    {
        using var repo = Diverged(conflict: true, x => CommitRaw(x, Raw));
        repo.Run("config", "rebase.backend", "apply");
        var operations = new MergeOps(repo.Runner);
        await operations.RebaseAsync(repo.RepoPath, "main");
        Resolve(repo);

        await operations.ContinueAsync(repo.RepoPath, RepoState.Rebasing);

        AssertMessage(repo, "HEAD", Cyrillic);
    }

    [Theory]
    [InlineData("merge.ff")]
    [InlineData("pull.ff")]
    [InlineData("branch.main.mergeOptions")]
    public async Task MergeWithAListThatCannotFastForward_KeepsTheSubjectReadable(string setting)
    {
        using var repo = Diverged(conflict: false, x => CommitRaw(x, Raw, "windows-1251"));
        repo.Checkout("main");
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

        if (setting == "pull.ff")
        {
            repo.Run("config", "branch.main.remote", ".");
            repo.Run("config", "branch.main.merge", "refs/heads/feature");
            await new RemoteOps(repo.Runner).PullAsync(repo.RepoPath, PullStrategy.Merge);
        }
        else
        {
            await new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "feature");
        }

        Assert.Contains(Cyrillic, ReadMessage(repo, "HEAD"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Continue_Cp1251AuthorWithAsciiMessage_KeepsTheAuthor(bool rebase)
    {
        using var repo = Diverged(conflict: true, x => CommitRaw(x, "ascii"u8.ToArray(), author: Raw));
        var operations = new MergeOps(repo.Runner);
        if (rebase)
        {
            await operations.RebaseAsync(repo.RepoPath, "main");
        }
        else
        {
            repo.Checkout("main");
            await operations.CherryPickAsync(repo.RepoPath, "feature");
        }

        Resolve(repo);
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var exception = await Record.ExceptionAsync(
            () => operations.ContinueAsync(repo.RepoPath, rebase ? RepoState.Rebasing : RepoState.CherryPicking));

        // git itself damages this author on "rebase --continue", so a refusal is correct there.
        if (rebase && exception is InvalidOperationException)
        {
            Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        }
        else
        {
            Assert.Null(exception);
            AssertAuthor(repo, Cyrillic);
        }
    }

    [Theory]
    [InlineData("rebase")]
    [InlineData("pull")]
    [InlineData("squash")]
    [InlineData("continue")]
    public async Task Cp1251MessageAndUtf8MessageThatFits_Works(string operation)
    {
        using var repo = Diverged(
            conflict: operation == "continue",
            x => CommitRaw(x, Raw, operation == "continue" ? "windows-1251" : null));
        CommitAsUtf8(repo, Cyrillic + " two");
        var operations = new MergeOps(repo.Runner);
        switch (operation)
        {
            case "rebase":
                await operations.RebaseAsync(repo.RepoPath, "main");
                break;
            case "pull":
                repo.Run("config", "branch.feature.remote", ".");
                repo.Run("config", "branch.feature.merge", "refs/heads/main");
                await new RemoteOps(repo.Runner).PullAsync(repo.RepoPath, PullStrategy.Rebase);
                break;
            case "squash":
                repo.Checkout("main");
                await operations.MergeAsync(repo.RepoPath, "feature", MergeMode.Squash);
                var shown = await MergeOps.ReadPendingMessageAsync(Path.Combine(repo.RepoPath, ".git"));
                await new CommitOps(repo.Runner).CommitAsync(repo.RepoPath, shown!);
                var message = ReadMessage(repo, "HEAD");
                Assert.Contains(Cyrillic + " two", message);
                Assert.Contains("    " + Cyrillic + "\n", message);
                return;
            default:
                Start(repo, "rebase", "main");
                Resolve(repo);
                await operations.ContinueAsync(repo.RepoPath, RepoState.Rebasing);
                break;
        }

        AssertMessage(repo, "HEAD", Cyrillic + " two");
        AssertMessage(repo, "HEAD~1", Cyrillic);
    }

    [Fact]
    public async Task MergeLog_Cp1251CommitThatGitDoesNotList_DoesNotBlock()
    {
        using var repo = Diverged(conflict: false, x => CommitRaw(x, Raw));
        for (var i = 0; i < 20; i++)
        {
            Commit(repo, "c" + i);
        }

        repo.Run("branch", "-m", "feature", Cyrillic);
        repo.Checkout("main");
        repo.Run("config", "merge.log", "true");

        await new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, Cyrillic);

        Assert.StartsWith($"Merge branch '{Cyrillic}'", ReadMessage(repo, "HEAD"));
    }

    [Theory]
    [InlineData("cp866")]
    [InlineData("UTF-8")]
    public async Task SquashMerge_WithAnotherLogOutputEncoding_StoresReadableText(string logEncoding)
    {
        using var repo = Diverged(conflict: false, x => CommitAsUtf8(x, Cyrillic));
        repo.Checkout("main");
        repo.Run("config", "i18n.logOutputEncoding", logEncoding);

        await new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "feature", MergeMode.Squash);
        var shown = await MergeOps.ReadPendingMessageAsync(Path.Combine(repo.RepoPath, ".git"));
        await new CommitOps(repo.Runner).CommitAsync(repo.RepoPath, shown!);

        // With UTF-8 as the log encoding, the message box must stay readable, as without the choice.
        if (logEncoding == "UTF-8")
        {
            Assert.Contains(Cyrillic, shown);
        }

        Assert.Contains(Cyrillic, ReadMessage(repo, "HEAD"));
    }

    [Theory]
    [InlineData("#", null, true)]
    [InlineData("#", "strip", true)]
    [InlineData("#", "default", true)]
    [InlineData(";", null, true)]
    [InlineData("//", null, true)]
    [InlineData("#", "whitespace", false)]
    [InlineData("#", "scissors", false)]
    [InlineData("#", "verbatim", false)]
    [InlineData("auto", null, false)]
    public async Task ContinueMerge_MatchesGit(string comment, string? cleanup, bool asMergeContinue)
    {
        using var repo = Diverged(conflict: true, x => Commit(x, "feature change"));
        repo.Checkout("main");
        repo.Run("config", "core.commentChar", comment);
        if (cleanup is not null)
        {
            repo.Run("config", "commit.cleanup", cleanup);
        }

        string[] merge = ["merge", "--no-edit", "-m", "Title\n\n#123 real line", "feature"];
        Start(repo, merge);
        Resolve(repo);
        await new MergeOps(repo.Runner).ContinueAsync(repo.RepoPath, RepoState.Merging);
        var actual = ReadMessage(repo, "HEAD");

        repo.Run("reset", "--quiet", "--hard", "HEAD~1");
        Start(repo, merge);
        Resolve(repo);
        await repo.Runner.RunAsync(
            repo.RepoPath,
            asMergeContinue ? ["merge", "--continue"] : ["commit", "--no-edit"],
            new GitOptions { AdditionalEnvironment = new Dictionary<string, string> { ["GIT_EDITOR"] = "true" } });

        Assert.Equal(ReadMessage(repo, "HEAD"), actual);
    }

    [Theory]
    [InlineData(PullStrategy.Merge)]
    [InlineData(PullStrategy.Rebase)]
    public async Task Pull_IntoAMirrorRefspec_Works(PullStrategy strategy)
    {
        using var repo = new TempRepo();
        using var other = new TempRepo();
        var bare = CreateBareRemote(repo);
        try
        {
            SeedRemote(repo, other, bare);
            other.Run("commit", "--quiet", "--allow-empty", "-m", "up");
            other.Run("push", "--quiet", "origin", "main");
            repo.Run("config", "remote.origin.fetch", "+refs/heads/*:refs/heads/*");
            repo.Run("config", "i18n.commitEncoding", "windows-1251");

            await new RemoteOps(repo.Runner).PullAsync(repo.RepoPath, strategy);

            AssertMessage(repo, "HEAD", "up");
        }
        finally
        {
            DeleteDirectory(bare);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Pull_NonAsciiBranchName_IsReadableOrNothingChanges(bool withList)
    {
        using var repo = Diverged(conflict: false, x => Commit(x, "feature change"));
        repo.Run("branch", "-m", "feature", Cyrillic + Han);
        repo.Checkout("main");
        if (withList)
        {
            repo.Run("config", "merge.log", "true");
        }

        repo.Run("config", "branch.main.remote", ".");
        repo.Run("config", "branch.main.merge", "refs/heads/" + Cyrillic + Han);
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;

        var exception = await Record.ExceptionAsync(
            () => new RemoteOps(repo.Runner).PullAsync(repo.RepoPath, PullStrategy.Merge));

        if (exception is null)
        {
            Assert.StartsWith($"Merge branch '{Cyrillic + Han}'", ReadMessage(repo, "HEAD"));
        }
        else
        {
            Assert.IsType<InvalidOperationException>(exception);
            Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        }
    }

    // "main" has one commit of its own. "feature" is checked out with the commit of "first".
    private static TempRepo Diverged(bool conflict, Action<TempRepo> first)
    {
        var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.Run("checkout", "--quiet", "-b", "feature");
        repo.WriteFile("file.txt", "feature");
        repo.Run("add", "-A");
        first(repo);
        repo.Checkout("main");
        repo.WriteFile(conflict ? "file.txt" : "main.txt", "main");
        repo.Commit("Main");
        repo.Checkout("feature");
        repo.Run("config", "i18n.commitEncoding", "windows-1251");
        return repo;
    }

    // Git would convert the text, so write the object by hand.
    private static void CommitRaw(TempRepo repo, byte[] message, string? encoding = null, byte[]? author = null)
    {
        repo.Run("add", "-A");
        var tree = repo.Run("write-tree").StandardOutput.Trim();
        var parent = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var path = Path.Combine(repo.RepoPath, ".git", "raw-commit");
        File.WriteAllBytes(path,
        [
            .. Encoding.ASCII.GetBytes($"tree {tree}\nparent {parent}\nauthor "),
            .. author ?? "t"u8.ToArray(),
            .. " <t@t> 1700000000 +0000\ncommitter t <t@t> 1700000000 +0000\n"u8,
            .. Encoding.ASCII.GetBytes(encoding is null ? "\n" : $"encoding {encoding}\n\n"),
            .. message,
            (byte)'\n',
        ]);
        repo.Run("update-ref", "HEAD", repo.Run("hash-object", "-t", "commit", "-w", path).StandardOutput.Trim());
    }

    private static void Commit(TempRepo repo, string message)
    {
        repo.Run("add", "-A");
        repo.Run("commit", "--quiet", "--allow-empty", "-m", message);
    }

    private static void CommitAsUtf8(TempRepo repo, string message)
    {
        repo.Run("add", "-A");
        repo.Run("-c", "i18n.commitEncoding=UTF-8", "commit", "--quiet", "--allow-empty", "-m", message);
    }

    private static void Start(TempRepo repo, params string[] arguments) =>
        repo.Runner.RunAsync(repo.RepoPath, arguments, new GitOptions { ThrowOnError = false }).GetAwaiter().GetResult();

    private static void Resolve(TempRepo repo)
    {
        repo.WriteFile("file.txt", "resolved");
        repo.Run("add", "file.txt");
    }

    // Decodes the commit as its encoding header says. Wrong bytes or a wrong header give other text.
    private static string ReadCommit(TempRepo repo, string revision)
    {
        using var stream = new MemoryStream();
        repo.Runner.RunToStreamAsync(repo.RepoPath, ["cat-file", "commit", revision], stream).GetAwaiter().GetResult();
        var bytes = stream.ToArray();
        var headers = Encoding.Latin1.GetString(bytes, 0, bytes.AsSpan().IndexOf("\n\n"u8));
        var encoding = headers.Contains("\nencoding windows-1251", StringComparison.Ordinal)
            ? CodePagesEncodingProvider.Instance.GetEncoding(1251)!
            : Encoding.UTF8;
        return encoding.GetString(bytes);
    }

    private static string ReadMessage(TempRepo repo, string revision)
    {
        var commit = ReadCommit(repo, revision);
        return commit[(commit.IndexOf("\n\n", StringComparison.Ordinal) + 2)..];
    }

    private static void AssertMessage(TempRepo repo, string revision, string expected) =>
        Assert.Equal(expected + "\n", ReadMessage(repo, revision));

    private static void AssertAuthor(TempRepo repo, string expected) =>
        Assert.Contains($"\nauthor {expected} <", ReadCommit(repo, "HEAD"));
}
