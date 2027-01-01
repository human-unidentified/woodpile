using System.Text;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class CommitMessageBytesTests
{
    // "Privet" in Cyrillic, encoded as cp1251, with trailing spaces that a cleanup would remove.
    private static readonly byte[] Cp1251Message = [0xCF, 0xF0, 0xE8, 0xE2, 0xE5, 0xF2, 0x20, 0x0A, 0x0A, 0x62, 0x20, 0x20, 0x0A];

    private const string Russian = "\u041F\u0440\u0438\u0432\u0435\u0442";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Amend_UnchangedCp1251Message_KeepsTheBytes(bool withNewFile)
    {
        using var repo = CreateRepo(configured: true);
        await CommitRawAsync(repo, Cp1251Message);
        var operations = new CommitOps(repo.Runner);
        var shown = await repo.ReadHeadMessageAsync();
        Assert.Contains('\uFFFD', shown);
        if (withNewFile)
        {
            repo.WriteFile("new.txt", "new");
            repo.Run("add", "new.txt");
        }

        await operations.CommitAsync(repo.RepoPath, shown, amend: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(Cp1251Message, await ReadMessageBytesAsync(repo));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" edited")]
    public async Task Amend_Cp1251MessageThatWouldChange_WritesNothing(string addition)
    {
        using var repo = CreateRepo(configured: false);
        await CommitRawAsync(repo, Cp1251Message);
        var operations = new CommitOps(repo.Runner);
        var shown = await repo.ReadHeadMessageAsync();
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.CommitAsync(repo.RepoPath, shown + addition, amend: true, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal(string.Empty, repo.Run("for-each-ref", "refs/woodpile").StandardOutput);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Amend_NewMessage_IsStoredAsUtf8(bool configured)
    {
        using var repo = CreateRepo(configured);
        await CommitRawAsync(repo, Cp1251Message);

        await new CommitOps(repo.Runner).CommitAsync(repo.RepoPath, Russian, amend: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(Encoding.UTF8.GetBytes(Russian + "\n"), await ReadMessageBytesAsync(repo));
        Assert.DoesNotContain("\nencoding ", repo.Run("cat-file", "commit", "HEAD").StandardOutput);
    }

    [Fact]
    public async Task Amend_UnchangedMessageWithEncodingHeader_KeepsTheText()
    {
        using var repo = CreateRepo(configured: false);
        await CommitRawAsync(repo, Cp1251Message, "windows-1251");
        var operations = new CommitOps(repo.Runner);
        var shown = await repo.ReadHeadMessageAsync();
        Assert.StartsWith(Russian, shown);

        await operations.CommitAsync(repo.RepoPath, shown, amend: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(shown, await repo.ReadHeadMessageAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Reword_UnchangedCp1251Head_KeepsTheBytesOrWritesNothing(bool configured)
    {
        using var repo = CreateRepo(configured);
        await CommitRawAsync(repo, Cp1251Message);
        var sha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var shown = await repo.ReadHeadMessageAsync();

        var exception = await Record.ExceptionAsync(
            () => new RewriteOps(repo.Runner).RewordAsync(repo.RepoPath, sha, shown, AppExecutableLocator.Locate(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(configured, exception is null);
        Assert.Equal(Cp1251Message, await ReadMessageBytesAsync(repo));
    }

    [Theory]
    [InlineData(RewriteAction.Reword)]
    [InlineData(RewriteAction.Fixup)]
    [InlineData(RewriteAction.Drop)]
    public async Task HistoryEdit_Cp1251MessageThatWouldChange_WritesNothing(RewriteAction action)
    {
        using var repo = CreateRepo(configured: false);
        repo.WriteFile("a.txt", "a");
        repo.Commit("first");
        repo.WriteFile("b.txt", "b");
        repo.Commit("second");
        var target = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        await CommitRawAsync(repo, Cp1251Message);
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;

        var operations = new RewriteOps(repo.Runner);

        Assert.Equal(
            CommitMessageRules.SetEncodingFirst(ShortHead(repo)),
            await operations.ReadHistoryEditBlockAsync(repo.RepoPath, target, action, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.DropAsync(repo.RepoPath, target, AppExecutableLocator.Locate(), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Commit_PreparedCp1251Message_KeepsTheBytesOrWritesNothing(bool configured)
    {
        using var repo = CreateRepo(configured);
        repo.WriteFile("a.txt", "a");
        repo.Run("add", "a.txt");
        var gitDir = Path.Combine(repo.RepoPath, ".git");
        File.WriteAllBytes(Path.Combine(gitDir, "MERGE_MSG"), Cp1251Message);
        var shown = await MergeOps.ReadPendingMessageAsync(gitDir, TestContext.Current.CancellationToken);
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;

        var exception = await Record.ExceptionAsync(
            () => new CommitOps(repo.Runner).CommitAsync(repo.RepoPath, shown!, cancellationToken: TestContext.Current.CancellationToken));

        if (configured)
        {
            Assert.Null(exception);
            // "strip" removes the trailing spaces, as git does for its prepared message.
            byte[] expected = [.. Cp1251Message[..6], 0x0A, 0x0A, 0x62, 0x0A];
            Assert.Equal(expected, await ReadMessageBytesAsync(repo));
        }
        else
        {
            Assert.IsType<InvalidOperationException>(exception);
            Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        }
    }

    [Fact]
    public async Task Amend_ValidMessageWithReplacementCharacter_IsAllowed()
    {
        using var repo = CreateRepo(configured: false);
        await CommitRawAsync(repo, Encoding.UTF8.GetBytes("Show \uFFFD here\n"));
        var operations = new CommitOps(repo.Runner);
        var shown = await repo.ReadHeadMessageAsync();

        await operations.CommitAsync(repo.RepoPath, shown + " now", amend: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(Encoding.UTF8.GetBytes("Show \uFFFD here now\n"), await ReadMessageBytesAsync(repo));
    }

    [Fact]
    public async Task Amend_UnchangedUtf8MessageWithOtherCommitEncoding_StaysUtf8()
    {
        using var repo = CreateRepo(configured: true);
        var message = Encoding.UTF8.GetBytes("Ship \U0001F680 \u4E2D\n");
        await CommitRawAsync(repo, message);
        var operations = new CommitOps(repo.Runner);
        var shown = await repo.ReadHeadMessageAsync();
        // git prints the message in the configured encoding unless it is asked for UTF-8.
        repo.WriteFile("new.txt", "new");
        repo.Run("add", "new.txt");

        await operations.CommitAsync(repo.RepoPath, shown, amend: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(message, await ReadMessageBytesAsync(repo));
        Assert.DoesNotContain("\nencoding ", repo.Run("cat-file", "commit", "HEAD").StandardOutput);
    }

    [Theory]
    [InlineData(RewriteAction.Reword)]
    [InlineData(RewriteAction.Fixup)]
    [InlineData(RewriteAction.Drop)]
    public async Task HistoryEdit_Utf8DescendantWithOtherCommitEncoding_IsBlocked(RewriteAction action)
    {
        using var repo = CreateRepo(configured: true);
        var target = CommitFile(repo, "a.txt");
        await CommitRawAsync(repo, Encoding.UTF8.GetBytes("Ship \U0001F680\n"));
        var head = ShortHead(repo);

        var reason = await new RewriteOps(repo.Runner).ReadHistoryEditBlockAsync(repo.RepoPath, target, action, TestContext.Current.CancellationToken);

        Assert.NotNull(reason);
        Assert.Contains(head, reason);
        Assert.Contains("Unset", reason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HistoryEdit_MixedEncodings_SaysSo(bool configured)
    {
        using var repo = CreateRepo(configured);
        var target = CommitFile(repo, "a.txt");
        await CommitRawAsync(repo, Cp1251Message);
        await CommitRawAsync(repo, Encoding.UTF8.GetBytes("Ship \U0001F680\n"));

        var reason = await new RewriteOps(repo.Runner).ReadHistoryEditBlockAsync(repo.RepoPath, target, RewriteAction.Drop, TestContext.Current.CancellationToken);

        Assert.NotNull(reason);
        Assert.Contains("mixed encodings", reason);
        Assert.DoesNotContain("Set i18n", reason);
    }

    [Theory]
    [InlineData(RewriteAction.Reword)]
    [InlineData(RewriteAction.Fixup)]
    [InlineData(RewriteAction.Drop)]
    public async Task HistoryEdit_DamagedCommitOnMergedSideBranch_IsAllowed(RewriteAction action)
    {
        using var repo = CreateRepo(configured: false);
        repo.Run("switch", "--quiet", "-c", "side");
        await CommitRawAsync(repo, Cp1251Message);
        repo.Run("switch", "--quiet", "-f", "main");
        CommitFile(repo, "parent.txt");
        var target = CommitFile(repo, "a.txt");
        repo.Run("merge", "--quiet", "--no-ff", "-m", "Merge side", "side");

        var reason = await new RewriteOps(repo.Runner).ReadHistoryEditBlockAsync(repo.RepoPath, target, action, TestContext.Current.CancellationToken);

        Assert.Null(reason);
    }

    [Fact]
    public async Task Reword_OlderCommitWithOtherCommitEncoding_StoresTheNewMessageReadable()
    {
        using var repo = CreateRepo(configured: true);
        var target = CommitFile(repo, "a.txt");
        CommitFile(repo, "b.txt");

        await new RewriteOps(repo.Runner).RewordAsync(repo.RepoPath, target, "Ship \U0001F680", AppExecutableLocator.Locate(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(
            "Ship \U0001F680",
            repo.Run("log", "-1", "--encoding=UTF-8", "--format=%s", "HEAD~1").StandardOutput.Trim());
    }

    [Theory]
    [InlineData("\u0424 new", false)]
    [InlineData("New message", true)]
    public async Task Reword_BelowCp1251CommitWithThatEncoding_AllowsOnlyAscii(string message, bool allowed)
    {
        using var repo = CreateRepo(configured: true);
        var target = CommitFile(repo, "a.txt");
        // No trailing spaces: the rebase strips them from every message that it writes again.
        byte[] legacy = [0xCF, 0xF0, 0x0A];
        await CommitRawAsync(repo, legacy);
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;

        var exception = await Record.ExceptionAsync(
            () => new RewriteOps(repo.Runner).RewordAsync(repo.RepoPath, target, message, AppExecutableLocator.Locate(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(allowed, exception is null);
        Assert.Equal(allowed, head != repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.Equal(legacy, await ReadMessageBytesAsync(repo));
    }

    private static string CommitFile(TempRepo repo, string name)
    {
        repo.WriteFile(name, name);
        repo.Commit(name);
        return repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
    }

    private static string ShortHead(TempRepo repo) => repo.Run("rev-parse", "HEAD").StandardOutput[..7];

    private static TempRepo CreateRepo(bool configured) =>
        SharedStart.Create($"{nameof(CommitMessageBytesTests)} {configured}", repo =>
        {
            repo.WriteFile("root.txt", "root");
            repo.Commit("root");
            if (configured)
            {
                repo.Run("config", "i18n.commitEncoding", "windows-1251");
            }
        });

    // Git converts a message that is not UTF-8 when it writes a commit, so write the object by hand.
    internal static Task CommitRawAsync(TempRepo repo, byte[] message, string? encoding = null)
    {
        repo.WriteFile("raw.txt", Guid.NewGuid().ToString());
        repo.Run("add", "raw.txt");
        var tree = repo.Run("write-tree").StandardOutput.Trim();
        var parent = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var header = $"tree {tree}\nparent {parent}\nauthor t <t@t> 1700000000 +0000\ncommitter t <t@t> 1700000000 +0000\n"
            + (encoding is null ? "\n" : $"encoding {encoding}\n\n");
        var path = Path.Combine(repo.RepoPath, ".git", "raw-commit");
        File.WriteAllBytes(path, [.. Encoding.ASCII.GetBytes(header), .. message]);
        var sha = repo.Run("hash-object", "-t", "commit", "-w", path).StandardOutput.Trim();
        repo.Run("update-ref", "HEAD", sha);
        return Task.CompletedTask;
    }

    private static async Task<byte[]> ReadMessageBytesAsync(TempRepo repo)
    {
        using var stream = new MemoryStream();
        await repo.Runner.RunToStreamAsync(repo.RepoPath, ["cat-file", "commit", "HEAD"], stream);
        var commit = stream.ToArray();
        return commit[(commit.AsSpan().IndexOf("\n\n"u8) + 2)..];
    }
}
