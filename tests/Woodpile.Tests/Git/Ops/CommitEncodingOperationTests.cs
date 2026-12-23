using System.Text;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.RemoteTestHelpers;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class CommitEncodingOperationTests
{
    // Cyrillic fits windows-1251. The Han character does not.
    private const string Message = "\u041F\u0440\u0438\u0432\u0435\u0442 \u6F22";
    private const string Branch = "\u0444\u0438\u0447\u0430-\u6F22";

    // "Pr" in cp1251, without an encoding header.
    private static readonly byte[] Legacy = [0xCF, 0xF0, 0x0A];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Merge_CyrillicBranch_IsStoredAsUtf8(bool conflict)
    {
        using var repo = CreateBranches(conflict);
        var operations = new MergeOps(repo.Runner);

        await operations.MergeAsync(repo.RepoPath, Branch, MergeMode.NoFastForward);
        if (conflict)
        {
            Resolve(repo);
            await operations.ContinueAsync(repo.RepoPath, RepoState.Merging);
        }

        AssertUtf8(repo, $"Merge branch '{Branch}'\n");
    }

    [Theory]
    [InlineData(';')]
    [InlineData('#')]
    public async Task ContinueMerge_PreparedOutsideInTheCommitEncoding_KeepsTheBytes(char comment)
    {
        using var repo = CreateBranches(conflict: true);
        repo.Run("config", "core.commentChar", comment.ToString());
        Start(repo, "merge", "--no-edit", "-m", "\u041F\u0440", Branch);
        File.WriteAllBytes(Path.Combine(repo.RepoPath, ".git", "MERGE_MSG"), [.. Legacy, .. Encoding.ASCII.GetBytes($"\n{comment} Conflicts:\n{comment}\tfile.txt\n")]);
        Resolve(repo);

        await new MergeOps(repo.Runner).ContinueAsync(repo.RepoPath, RepoState.Merging);

        AssertWindows1251(repo, Legacy);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SquashMerge_ThenCommit_IsStoredAsUtf8(bool conflict)
    {
        using var repo = CreateBranches(conflict);
        // Without the Han character git can convert the subject in SQUASH_MSG.
        repo.Checkout(Branch);
        repo.Run("-c", "i18n.commitEncoding=UTF-8", "commit", "--quiet", "--amend", "-m", Message[..6]);
        repo.Checkout("main");

        await new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, Branch, MergeMode.Squash);
        if (conflict)
        {
            Resolve(repo);
        }

        var shown = await MergeOps.ReadPendingMessageAsync(Path.Combine(repo.RepoPath, ".git"));
        Assert.Contains(Message[..6], shown);
        await new CommitOps(repo.Runner).CommitAsync(repo.RepoPath, shown!);

        AssertUtf8(repo, shown + "\n");
    }

    [Theory]
    [InlineData("cherry-pick", false)]
    [InlineData("cherry-pick", true)]
    [InlineData("revert", false)]
    [InlineData("revert", true)]
    [InlineData("rebase", false)]
    [InlineData("rebase", true)]
    public async Task Replay_Utf8Message_IsStoredAsUtf8(string operation, bool conflict)
    {
        using var repo = CreateBranches(conflict);

        await RunAsync(repo, operation, conflict);

        if (operation == "revert")
        {
            var commit = ReadCommit(repo);
            Assert.StartsWith($"\n\nRevert \"{Message}\"\n", commit[commit.IndexOf("\n\n", StringComparison.Ordinal)..]);
            Assert.DoesNotContain("\nencoding ", commit);
            Assert.DoesNotContain("Conflicts", commit);
        }
        else
        {
            AssertUtf8(repo, Message + "\n");
        }
    }

    [Theory]
    [InlineData("cherry-pick", false)]
    [InlineData("cherry-pick", true)]
    [InlineData("revert", false)]
    [InlineData("revert", true)]
    [InlineData("rebase", false)]
    [InlineData("rebase", true)]
    public async Task Replay_Cp1251MessageWithoutHeader_KeepsTheBytes(string operation, bool conflict)
    {
        using var repo = CreateBranches(conflict, legacy: true);

        await RunAsync(repo, operation, conflict);

        var bytes = ReadCommitBytes(repo);
        Assert.Contains("\nencoding windows-1251\n", Encoding.Latin1.GetString(bytes));
        Assert.True(bytes.AsSpan().IndexOf(Legacy.AsSpan(0, 2)) >= 0);
        Assert.DoesNotContain("Conflicts", Encoding.Latin1.GetString(bytes));
    }

    [Theory]
    [InlineData("cherry-pick")]
    [InlineData("revert")]
    public async Task Continue_StartedOutsideWithAnUnsupportedCharacter_IsStoredAsUtf8(string operation)
    {
        using var repo = CreateBranches(conflict: true);
        if (operation == "revert")
        {
            repo.Checkout(Branch);
            repo.WriteFile("file.txt", "later");
            repo.Commit("later");
        }

        Start(repo, operation, "--no-edit", operation == "revert" ? "HEAD~1" : Branch);
        Resolve(repo);

        await new MergeOps(repo.Runner).ContinueAsync(
            repo.RepoPath, operation == "revert" ? RepoState.Reverting : RepoState.CherryPicking);

        var commit = ReadCommit(repo);
        Assert.Contains(Message, commit);
        Assert.DoesNotContain("\nencoding ", commit);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Rebase_Cp1251AndUnsupportedCharacter_WritesNothing(bool conflict)
    {
        using var repo = CreateBranches(conflict, legacy: true);
        repo.Checkout(Branch);
        repo.WriteFile("other.txt", "other");
        repo.Commit("other");
        CommitAsUtf8(repo, Message);
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new MergeOps(repo.Runner).RebaseAsync(repo.RepoPath, "main"));

        Assert.Contains("mixed encodings", exception.Message);
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal(string.Empty, repo.Run("for-each-ref", "refs/woodpile").StandardOutput);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RebaseSkipOrContinue_LaterUtf8Commit_IsStoredAsUtf8(bool skip)
    {
        using var repo = CreateBranches(conflict: true);
        repo.Checkout(Branch);
        repo.WriteFile("other.txt", "other");
        repo.Run("add", "-A");
        CommitAsUtf8(repo, "Next " + Message);
        Start(repo, "rebase", "main");
        var operations = new MergeOps(repo.Runner);

        if (skip)
        {
            await operations.SkipAsync(repo.RepoPath, RepoState.Rebasing);
        }
        else
        {
            Resolve(repo);
            await operations.ContinueAsync(repo.RepoPath, RepoState.Rebasing);
        }

        AssertUtf8(repo, "Next " + Message + "\n");
    }

    [Fact]
    public async Task Merge_LogWithCp1251SubjectAndCyrillicBranch_WritesNothing()
    {
        using var repo = CreateBranches(conflict: false, legacy: true);
        repo.Run("config", "merge.log", "true");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, Branch));

        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
    }

    [Fact]
    public async Task Merge_LogWithCp1251SubjectAndAsciiBranch_KeepsTheBytes()
    {
        using var repo = CreateBranches(conflict: false, legacy: true);
        repo.Run("config", "merge.log", "true");
        repo.Run("branch", "-m", Branch, "feature");

        await new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "feature");

        var bytes = ReadCommitBytes(repo);
        Assert.Contains("\nencoding windows-1251\n", Encoding.Latin1.GetString(bytes));
        Assert.True(bytes.AsSpan().IndexOf(Legacy) >= 0);
    }

    [Fact]
    public async Task Pull_LogWithIncomingCp1251Subject_ChangesNothing()
    {
        using var repo = new TempRepo();
        using var other = new TempRepo();
        var bare = CreateBareRemote(repo);
        try
        {
            SeedRemote(repo, other, bare);
            File.WriteAllBytes(Path.Combine(other.RepoPath, ".git", "raw-message"), Legacy);
            other.Run("-c", "i18n.commitEncoding=windows-1251", "commit", "--quiet", "--allow-empty", "-F", ".git/raw-message");
            other.Run("push", "--quiet", "origin", "main");
            repo.Run("commit", "--quiet", "--allow-empty", "-m", "local");
            repo.Run("config", "i18n.commitEncoding", "windows-1251");
            var head = repo.Run("rev-parse", "HEAD").StandardOutput;

            await Assert.ThrowsAsync<InvalidOperationException>(() => new RemoteOps(repo.Runner)
                .PullWithOptionsAsync(repo.RepoPath, new PullOptions("origin", "main", IncludeMessages: true)));

            Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        }
        finally
        {
            DeleteDirectory(bare);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Pull_IntoARepositoryWithoutCommits_Works(bool rebase)
    {
        using var repo = new TempRepo();
        using var other = new TempRepo();
        var bare = CreateBareRemote(repo);
        try
        {
            other.Run("commit", "--quiet", "--allow-empty", "-m", "first");
            other.Run("push", "--quiet", bare, "main");
            repo.Run("remote", "add", "origin", bare);
            repo.Run("config", "i18n.commitEncoding", "windows-1251");

            await new RemoteOps(repo.Runner).PullWithOptionsAsync(
                repo.RepoPath, new PullOptions("origin", "main", Rebase: rebase));

            Assert.Equal(other.Run("rev-parse", "HEAD").StandardOutput, repo.Run("rev-parse", "HEAD").StandardOutput);
        }
        finally
        {
            DeleteDirectory(bare);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Pull_CreatesUtf8Commit(bool rebase, bool withOptions)
    {
        using var repo = new TempRepo();
        using var other = new TempRepo();
        var bare = CreateBareRemote(repo);
        try
        {
            SeedRemote(repo, other, bare);
            other.WriteFile("remote.txt", "remote");
            other.Commit("remote change");
            other.Run("push", "--quiet", "origin", "main");
            repo.WriteFile("local.txt", "local");
            repo.Run("add", "-A");
            CommitAsUtf8(repo, Message);
            repo.Run("config", "i18n.commitEncoding", "windows-1251");
            var operations = new RemoteOps(repo.Runner);

            if (withOptions)
            {
                await operations.PullWithOptionsAsync(
                    repo.RepoPath, new PullOptions("origin", "main", IncludeMessages: true, Rebase: rebase));
            }
            else
            {
                await operations.PullAsync(repo.RepoPath, rebase ? PullStrategy.Rebase : PullStrategy.Merge);
            }

            var commit = ReadCommit(repo);
            Assert.DoesNotContain("\nencoding ", commit);
            Assert.Contains(rebase ? Message : "Merge branch 'main' of ", commit);
        }
        finally
        {
            DeleteDirectory(bare);
        }
    }

    [Theory]
    [InlineData("fixup")]
    [InlineData("drop")]
    public async Task HistoryEdit_Utf8DescendantWithOtherCommitEncoding_StaysUtf8(string action)
    {
        using var repo = new TempRepo();
        repo.WriteFile("root.txt", "root");
        repo.Commit("root");
        repo.WriteFile("a.txt", "a");
        repo.Commit("a");
        var target = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("b.txt", "b");
        repo.Run("add", "-A");
        CommitAsUtf8(repo, Message);
        repo.Run("config", "i18n.commitEncoding", "windows-1251");
        var operations = new RewriteOps(repo.Runner);

        Assert.Null(await operations.ReadHistoryEditBlockAsync(repo.RepoPath, target, action));
        if (action == "drop")
        {
            await operations.DropAsync(repo.RepoPath, target, AppExecutableLocator.Locate());
        }
        else
        {
            await operations.FixupAsync(repo.RepoPath, target, AppExecutableLocator.Locate());
        }

        AssertUtf8(repo, Message + "\n");
    }

    [Fact]
    public async Task Drop_BelowACommitWithACp1251Author_KeepsTheBytes()
    {
        using var repo = new TempRepo();
        repo.WriteFile("root.txt", "root");
        repo.Commit("root");
        repo.WriteFile("a.txt", "a");
        repo.Commit("a");
        var target = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("b.txt", "b");
        repo.Run("add", "-A");
        var tree = repo.Run("write-tree").StandardOutput.Trim();
        var path = Path.Combine(repo.RepoPath, ".git", "raw-commit");
        File.WriteAllBytes(path,
        [
            .. Encoding.ASCII.GetBytes($"tree {tree}\nparent {target}\nauthor "),
            .. Legacy[..2],
            .. Encoding.ASCII.GetBytes(" <t@t> 1700000000 +0000\ncommitter t <t@t> 1700000000 +0000\n\nb\n"),
        ]);
        repo.Run("update-ref", "HEAD", repo.Run("hash-object", "-t", "commit", "-w", path).StandardOutput.Trim());
        repo.Run("config", "i18n.commitEncoding", "windows-1251");

        await new RewriteOps(repo.Runner).DropAsync(repo.RepoPath, target, AppExecutableLocator.Locate());

        var bytes = ReadCommitBytes(repo);
        Assert.True(bytes.AsSpan().IndexOf(Legacy.AsSpan(0, 2)) >= 0);
        Assert.Contains("\nencoding windows-1251\n", Encoding.Latin1.GetString(bytes));
    }

    // main and Branch change the same file when conflict is true. The repository then gets windows-1251.
    private static TempRepo CreateBranches(bool conflict, bool legacy = false)
    {
        var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.Branch(Branch);
        repo.Checkout(Branch);
        repo.WriteFile("file.txt", "feature");
        repo.Run("add", "-A");
        if (legacy)
        {
            // Git would convert the message, so write the object by hand.
            var tree = repo.Run("write-tree").StandardOutput.Trim();
            var parent = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
            var header = $"tree {tree}\nparent {parent}\nauthor t <t@t> 1700000000 +0000\ncommitter t <t@t> 1700000000 +0000\n\n";
            var path = Path.Combine(repo.RepoPath, ".git", "raw-commit");
            File.WriteAllBytes(path, [.. Encoding.ASCII.GetBytes(header), .. Legacy]);
            repo.Run("update-ref", "HEAD", repo.Run("hash-object", "-t", "commit", "-w", path).StandardOutput.Trim());
        }
        else
        {
            CommitAsUtf8(repo, Message);
        }

        repo.Checkout("main");
        repo.WriteFile(conflict ? "file.txt" : "main.txt", "main");
        repo.Commit("Main change");
        repo.Run("config", "i18n.commitEncoding", "windows-1251");
        return repo;
    }

    private static async Task RunAsync(TempRepo repo, string operation, bool conflict)
    {
        var operations = new MergeOps(repo.Runner);
        RepoState state;
        if (operation == "cherry-pick")
        {
            await operations.CherryPickAsync(repo.RepoPath, Branch);
            state = RepoState.CherryPicking;
        }
        else if (operation == "rebase")
        {
            repo.Checkout(Branch);
            await operations.RebaseAsync(repo.RepoPath, "main");
            state = RepoState.Rebasing;
        }
        else
        {
            repo.Checkout(Branch);
            if (conflict)
            {
                repo.WriteFile("file.txt", "later");
                repo.Commit("later");
            }

            await operations.RevertAsync(repo.RepoPath, conflict ? "HEAD~1" : "HEAD");
            state = RepoState.Reverting;
        }

        if (conflict)
        {
            Resolve(repo);
            await operations.ContinueAsync(repo.RepoPath, state);
        }
    }

    private static void CommitAsUtf8(TempRepo repo, string message) =>
        repo.Run("-c", "i18n.commitEncoding=UTF-8", "commit", "--quiet", "--allow-empty", "-m", message);

    // Starts an operation as a user does it outside Woodpile. It stops on the conflict.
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

    private static void AssertUtf8(TempRepo repo, string message)
    {
        var bytes = ReadCommitBytes(repo);
        var start = bytes.AsSpan().IndexOf("\n\n"u8);
        Assert.DoesNotContain("\nencoding ", Encoding.ASCII.GetString(bytes, 0, start));
        Assert.Equal(Encoding.UTF8.GetBytes(message), bytes[(start + 2)..]);
    }

    private static void AssertWindows1251(TempRepo repo, byte[] message)
    {
        var bytes = ReadCommitBytes(repo);
        var start = bytes.AsSpan().IndexOf("\n\n"u8);
        Assert.Contains("\nencoding windows-1251", Encoding.ASCII.GetString(bytes, 0, start));
        Assert.Equal(message, bytes[(start + 2)..]);
    }
}
