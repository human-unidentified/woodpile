using System.Text;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RepoTreeOpsBlobTests
{
    private const int Limit = 1024 * 1024;

    [Fact]
    public async Task ReadBlobAsync_Utf8TextWithAndWithoutBom_ReturnsSameText()
    {
        using var repo = new TempRepo();
        File.WriteAllBytes(Path.Combine(repo.RepoPath, "plain.txt"), Encoding.UTF8.GetBytes("один\ntwo\n"));
        File.WriteAllBytes(Path.Combine(repo.RepoPath, "bom.txt"), [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes("один\ntwo\n")]);
        repo.Commit("First");

        var plain = await ReadAsync(repo, "plain.txt");
        var bom = await ReadAsync(repo, "bom.txt");

        Assert.Equal(BlobContentKind.Text, plain.Kind);
        Assert.Equal("один\ntwo\n", plain.Text);
        Assert.Equal(plain.Text, bom.Text);
        Assert.Equal(plain.Size + 3, bom.Size);
    }

    [Fact]
    public async Task ReadBlobAsync_EmptyFile_ReturnsEmpty()
    {
        using var repo = new TempRepo();
        repo.WriteFile("e.txt", string.Empty);
        repo.Commit("First");

        Assert.Equal(BlobContentKind.Empty, (await ReadAsync(repo, "e.txt")).Kind);
    }

    [Fact]
    public async Task ReadBlobAsync_FileWithNul_ReturnsBinary()
    {
        using var repo = new TempRepo();
        File.WriteAllBytes(Path.Combine(repo.RepoPath, "b.bin"), [1, 2, 0, 3, 4]);
        repo.Commit("First");

        var content = await ReadAsync(repo, "b.bin");

        Assert.Equal(BlobContentKind.Binary, content.Kind);
        Assert.Equal(5, content.Size);
    }

    [Fact]
    public async Task ReadBlobAsync_LfsPointer_ReturnsPointerText()
    {
        using var repo = new TempRepo();
        const string pointer = "version https://git-lfs.github.com/spec/v1\noid sha256:4d7a2146\nsize 12345\n";
        repo.WriteFile("big.psd", pointer);
        repo.Commit("First");

        var content = await ReadAsync(repo, "big.psd");

        Assert.Equal(BlobContentKind.LfsPointer, content.Kind);
        Assert.Equal(pointer, content.Text);
    }

    [Fact]
    public async Task ReadBlobAsync_FileOverLimit_IsNotRead()
    {
        using var repo = new TempRepo();
        repo.WriteFile("big.txt", new string('x', 2000));
        repo.Commit("First");
        var log = new BlameTestHelpers.RecordingLog();
        var ops = new RepoTreeOps(new GitRunner(repo.Runner.ExecutablePath, log));
        var entry = await FindAsync(ops, repo, "big.txt");

        var content = await ops.ReadBlobAsync(repo.RepoPath, entry.Oid, entry.Size!.Value, 1000, TestContext.Current.CancellationToken);

        Assert.Equal(BlobContentKind.TooLarge, content.Kind);
        Assert.Equal(2000, content.Size);
        Assert.DoesNotContain(log.Entries, e => e.Arguments.Contains("cat-file"));
    }

    [Fact]
    public async Task SaveBlobAsync_BinaryFile_WritesSameBytes()
    {
        using var repo = new TempRepo();
        var bytes = new byte[300_000];
        new Random(42).NextBytes(bytes);
        bytes[0] = 0x0D;
        bytes[1] = 0x0A;
        bytes[2] = 0xFF;
        bytes[3] = 0x1A;
        File.WriteAllBytes(Path.Combine(repo.RepoPath, "data.bin"), bytes);
        repo.Commit("First");
        var ops = new RepoTreeOps(repo.Runner);
        var entry = await FindAsync(ops, repo, "data.bin");
        var target = Path.Combine(repo.RepoPath, "saved.out");

        await ops.SaveBlobAsync(repo.RepoPath, entry.Oid, target, TestContext.Current.CancellationToken);

        Assert.Equal(bytes, await File.ReadAllBytesAsync(target, TestContext.Current.CancellationToken));
        Assert.Empty(Directory.GetFiles(repo.RepoPath, "*.tmp"));
    }

    [Fact]
    public async Task SaveBlobAsync_CrLfText_KeepsLineEndings()
    {
        using var repo = new TempRepo();
        repo.Run("config", "--local", "core.autocrlf", "false");
        File.WriteAllBytes(Path.Combine(repo.RepoPath, "w.txt"), "a\r\nb\r\n"u8.ToArray());
        repo.Commit("First");
        var ops = new RepoTreeOps(repo.Runner);
        var entry = await FindAsync(ops, repo, "w.txt");
        var target = Path.Combine(repo.RepoPath, "saved.out");

        await ops.SaveBlobAsync(repo.RepoPath, entry.Oid, target, TestContext.Current.CancellationToken);

        Assert.Equal("a\r\nb\r\n"u8.ToArray(), await File.ReadAllBytesAsync(target, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SaveBlobAsync_LongUnicodeTargetName_UsesAShortTemporaryName()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "a\n");
        repo.Commit("First");
        var ops = new RepoTreeOps(repo.Runner);
        var entry = await FindAsync(ops, repo, "a.txt");
        var target = Path.Combine(repo.RepoPath, new string('文', 80) + ".txt");

        await ops.SaveBlobAsync(repo.RepoPath, entry.Oid, target, TestContext.Current.CancellationToken);

        Assert.Equal("a\n", await File.ReadAllTextAsync(target, TestContext.Current.CancellationToken));
        Assert.Empty(Directory.GetFiles(repo.RepoPath, "*.tmp"));
    }

    [Fact]
    public async Task SaveBlobAsync_UnknownObject_KeepsExistingTargetAndLeavesNoTempFile()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "a\n");
        repo.Commit("First");
        var target = Path.Combine(repo.RepoPath, "saved.out");
        await File.WriteAllTextAsync(target, "keep me", TestContext.Current.CancellationToken);
        var ops = new RepoTreeOps(repo.Runner);

        await Assert.ThrowsAsync<GitException>(
            () => ops.SaveBlobAsync(repo.RepoPath, new string('0', 40), target, TestContext.Current.CancellationToken));

        Assert.Equal("keep me", await File.ReadAllTextAsync(target, TestContext.Current.CancellationToken));
        Assert.Empty(Directory.GetFiles(repo.RepoPath, "*.tmp"));
    }

    [Fact]
    public async Task ReadBlobAsync_NegativeSize_Throws()
    {
        using var repo = new TempRepo();
        var ops = new RepoTreeOps(repo.Runner);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => ops.ReadBlobAsync(repo.RepoPath, new string('0', 40), -1, Limit, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ReadBlobAsync_WrongSmallSize_StopsAtLimitAndReturnsTooLarge()
    {
        using var repo = new TempRepo();
        repo.WriteFile("big.txt", new string('x', 5000));
        repo.Commit("First");
        var ops = new RepoTreeOps(repo.Runner);
        var entry = await FindAsync(ops, repo, "big.txt");

        var content = await ops.ReadBlobAsync(repo.RepoPath, entry.Oid, 10, 1000, TestContext.Current.CancellationToken);

        Assert.Equal(BlobContentKind.TooLarge, content.Kind);
        Assert.Equal(string.Empty, content.Text);
    }

    [Fact]
    public async Task ReadBlobAsync_ExactUnicodeBom_RemovedAndCrLfKept()
    {
        using var repo = new TempRepo();
        repo.Run("config", "--local", "core.autocrlf", "false");
        File.WriteAllBytes(Path.Combine(repo.RepoPath, "bom.txt"), [.. Encoding.UTF8.Preamble, .. "a\r\nb\r\n"u8.ToArray()]);
        repo.Commit("First");

        var content = await ReadAsync(repo, "bom.txt");

        Assert.Equal(BlobContentKind.Text, content.Kind);
        Assert.Equal("a\r\nb\r\n", content.Text);
    }

    [Fact]
    public async Task ReadBlobAsync_ExactLimit_IsText_AndOneByteOverDoesNotRunCatFile()
    {
        using var repo = new TempRepo();
        repo.WriteFile("exact.txt", "abcd");
        repo.WriteFile("over.txt", "abcde");
        repo.Commit("First");
        var log = new BlameTestHelpers.RecordingLog();
        var ops = new RepoTreeOps(new GitRunner(repo.Runner.ExecutablePath, log));
        var entries = await ops.ListAsync(repo.RepoPath, "HEAD", TestContext.Current.CancellationToken);
        var exact = entries.Single(entry => entry.Name == "exact.txt");
        var over = entries.Single(entry => entry.Name == "over.txt");

        log.Entries.Clear();
        var exactContent = await ops.ReadBlobAsync(repo.RepoPath, exact.Oid, exact.Size!.Value, 4, TestContext.Current.CancellationToken);
        log.Entries.Clear();
        var overContent = await ops.ReadBlobAsync(repo.RepoPath, over.Oid, over.Size!.Value, 4, TestContext.Current.CancellationToken);

        Assert.Equal(BlobContentKind.Text, exactContent.Kind);
        Assert.Equal("abcd", exactContent.Text);
        Assert.Equal(BlobContentKind.TooLarge, overContent.Kind);
        Assert.DoesNotContain(log.Entries, entry => entry.Arguments.Contains("cat-file"));
    }

    [Theory]
    [InlineData("version https://git-lfs.github.com/spec/v1\noid sha256:abc\n")]
    [InlineData("version https://git-lfs.github.com/spec/v1\nsize 123\n")]
    [InlineData("version https://git-lfs.github.com/spec/v1\n")]
    [InlineData("not a pointer\noid sha256:abc\nsize 123\n")]
    public async Task ReadBlobAsync_IncompleteOrOtherPointer_IsText(string content)
    {
        using var repo = new TempRepo();
        repo.WriteFile("doc.txt", content);
        repo.Commit("First");

        var read = await ReadAsync(repo, "doc.txt");

        Assert.Equal(BlobContentKind.Text, read.Kind);
        Assert.Equal(content, read.Text);
    }

    [Fact]
    public async Task ReadBlobAsync_LfsPointerOver1024Bytes_IsText()
    {
        using var repo = new TempRepo();
        var pointer = "version https://git-lfs.github.com/spec/v1\noid sha256:abc\nsize 123\n" + new string('x', 1200);
        repo.WriteFile("big.psd", pointer);
        repo.Commit("First");

        var content = await ReadAsync(repo, "big.psd");

        Assert.Equal(BlobContentKind.Text, content.Kind);
        Assert.Equal(pointer, content.Text);
    }

    [Fact]
    public async Task ReadBlobAsync_DocumentQuotingLfsFirstLine_IsText()
    {
        using var repo = new TempRepo();
        repo.WriteFile("doc.md", "version https://git-lfs.github.com/spec/v1\nThis line explains the format.\n");
        repo.Commit("First");

        Assert.Equal(BlobContentKind.Text, (await ReadAsync(repo, "doc.md")).Kind);
    }

    [Fact]
    public async Task SaveBlobAsync_Cancelled_LeavesNoTempFileAndNoTarget()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "a\n");
        repo.Commit("First");
        var ops = new RepoTreeOps(repo.Runner);
        var entry = await FindAsync(ops, repo, "a.txt");
        var target = Path.Combine(repo.RepoPath, "saved.out");
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => ops.SaveBlobAsync(repo.RepoPath, entry.Oid, target, cancellation.Token));

        Assert.False(File.Exists(target));
        Assert.Empty(Directory.GetFiles(repo.RepoPath, "*.tmp"));
    }

    private static async Task<TreeEntry> FindAsync(RepoTreeOps ops, TempRepo repo, string name)
    {
        var root = await ops.ListAsync(repo.RepoPath, "HEAD");
        return root.Single(e => e.Name == name);
    }

    private static async Task<BlobContent> ReadAsync(TempRepo repo, string name)
    {
        var ops = new RepoTreeOps(repo.Runner);
        var entry = await FindAsync(ops, repo, name);
        return await ops.ReadBlobAsync(repo.RepoPath, entry.Oid, entry.Size!.Value, Limit);
    }
}
