using System.Text;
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
        var shown = await operations.ReadLastCommitMessageAsync(repo.RepoPath);
        Assert.Contains('\uFFFD', shown);
        if (withNewFile)
        {
            repo.WriteFile("new.txt", "new");
            repo.Run("add", "new.txt");
        }

        await operations.CommitAsync(repo.RepoPath, shown, amend: true);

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
        var shown = await operations.ReadLastCommitMessageAsync(repo.RepoPath);
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.CommitAsync(repo.RepoPath, shown + addition, amend: true));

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

        await new CommitOps(repo.Runner).CommitAsync(repo.RepoPath, Russian, amend: true);

        Assert.Equal(Encoding.UTF8.GetBytes(Russian + "\n"), await ReadMessageBytesAsync(repo));
        Assert.DoesNotContain("\nencoding ", repo.Run("cat-file", "commit", "HEAD").StandardOutput);
    }

    [Fact]
    public async Task Amend_UnchangedMessageWithEncodingHeader_KeepsTheText()
    {
        using var repo = CreateRepo(configured: false);
        await CommitRawAsync(repo, Cp1251Message, "windows-1251");
        var operations = new CommitOps(repo.Runner);
        var shown = await operations.ReadLastCommitMessageAsync(repo.RepoPath);
        Assert.StartsWith(Russian, shown);

        await operations.CommitAsync(repo.RepoPath, shown, amend: true);

        Assert.Equal(shown, await operations.ReadLastCommitMessageAsync(repo.RepoPath));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Reword_UnchangedCp1251Head_KeepsTheBytesOrWritesNothing(bool configured)
    {
        using var repo = CreateRepo(configured);
        await CommitRawAsync(repo, Cp1251Message);
        var sha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var shown = await new CommitOps(repo.Runner).ReadLastCommitMessageAsync(repo.RepoPath);

        var exception = await Record.ExceptionAsync(
            () => new RewriteOps(repo.Runner).RewordAsync(repo.RepoPath, sha, shown, AppExecutableLocator.Locate()));

        Assert.Equal(configured, exception is null);
        Assert.Equal(Cp1251Message, await ReadMessageBytesAsync(repo));
    }

    [Theory]
    [InlineData("reword")]
    [InlineData("fixup")]
    [InlineData("drop")]
    public async Task HistoryEdit_Cp1251MessageThatWouldChange_WritesNothing(string action)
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
            CommitMessageRules.HistoryWouldChange,
            await operations.ReadHistoryEditBlockAsync(repo.RepoPath, target, action));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.DropAsync(repo.RepoPath, target, AppExecutableLocator.Locate()));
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
        var shown = await MergeOps.ReadPendingMessageAsync(gitDir);
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;

        var exception = await Record.ExceptionAsync(
            () => new CommitOps(repo.Runner).CommitAsync(repo.RepoPath, shown!));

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

    private static TempRepo CreateRepo(bool configured)
    {
        var repo = new TempRepo();
        repo.WriteFile("root.txt", "root");
        repo.Commit("root");
        if (configured)
        {
            repo.Run("config", "i18n.commitEncoding", "windows-1251");
        }

        return repo;
    }

    // Git converts a message that is not UTF-8 when it writes a commit, so write the object by hand.
    private static Task CommitRawAsync(TempRepo repo, byte[] message, string? encoding = null)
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
