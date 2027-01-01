using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.BlameTestHelpers;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class BlameContentTests
{
    [Fact]
    public async Task ReadContent_CrLfFileWithAutoCrLf_HasSameLineCountAsGit()
    {
        using var repo = new TempRepo();
        repo.Run("config", "--local", "core.autocrlf", "true");
        repo.WriteFile("f.txt", "one\r\ntwo\r\nthree\r\n");
        CommitAs(repo, "Ann", "first");

        var content = await new BlameOps(repo.Runner).ReadContentAsync(repo.RepoPath, null, "f.txt", cancellationToken: TestContext.Current.CancellationToken);
        var entries = await StreamAsync(repo, null, "f.txt");

        Assert.Equal(BlameContentKind.Text, content.Kind);
        Assert.Equal(3, content.LineCount);
        Assert.Equal(3, entries.Sum(e => e.LineCount));
        Assert.DoesNotContain(entries, e => e.Commit.IsUncommitted);
    }

    [Fact]
    public async Task ReadContent_Revision_ReadsBlobLines()
    {
        using var repo = new TempRepo();
        repo.WriteFile("f.txt", "один\ntwo\n");
        var sha = CommitAs(repo, "Ann", "first");
        repo.WriteFile("f.txt", "changed\n");

        var content = await new BlameOps(repo.Runner).ReadContentAsync(repo.RepoPath, sha, "f.txt", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(BlameContentKind.Text, content.Kind);
        Assert.Equal(["один", "two"], content.Lines);
    }

    [Fact]
    public async Task ReadContent_BinaryFile_ReturnsBinaryWithoutStartingBlame()
    {
        using var repo = new TempRepo();
        File.WriteAllBytes(Path.Combine(repo.RepoPath, "b.bin"), [1, 2, 0, 3, 4]);
        var sha = CommitAs(repo, "Ann", "binary");
        var log = new RecordingLog();
        var ops = new BlameOps(new GitRunner(repo.Runner.ExecutablePath, log));

        var committed = await ops.ReadContentAsync(repo.RepoPath, sha, "b.bin", cancellationToken: TestContext.Current.CancellationToken);
        var onDisk = await ops.ReadContentAsync(repo.RepoPath, null, "b.bin", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(BlameContentKind.Binary, committed.Kind);
        Assert.Equal(BlameContentKind.Binary, onDisk.Kind);
        Assert.DoesNotContain(log.Entries, e => e.Arguments.Contains("blame"));
    }

    [Fact]
    public async Task ReadContent_EmptyFile_ReturnsEmpty()
    {
        using var repo = new TempRepo();
        repo.WriteFile("e.txt", string.Empty);
        var sha = CommitAs(repo, "Ann", "empty");
        var ops = new BlameOps(repo.Runner);

        Assert.Equal(BlameContentKind.Empty, (await ops.ReadContentAsync(repo.RepoPath, sha, "e.txt", cancellationToken: TestContext.Current.CancellationToken)).Kind);
        Assert.Equal(BlameContentKind.Empty, (await ops.ReadContentAsync(repo.RepoPath, null, "e.txt", cancellationToken: TestContext.Current.CancellationToken)).Kind);
        Assert.Empty(await StreamAsync(repo, sha, "e.txt"));
    }

    [Fact]
    public async Task ReadContent_NoTrailingNewline_KeepsLastLine()
    {
        using var repo = new TempRepo();
        repo.WriteFile("f.txt", "one\ntwo");
        var sha = CommitAs(repo, "Ann", "first");

        var content = await new BlameOps(repo.Runner).ReadContentAsync(repo.RepoPath, sha, "f.txt", cancellationToken: TestContext.Current.CancellationToken);
        var entries = await StreamAsync(repo, sha, "f.txt");

        Assert.Equal(["one", "two"], content.Lines);
        Assert.Equal(2, entries.Sum(e => e.LineCount));
    }

    [Fact]
    public async Task ReadContent_TooManyLines_ReturnsTooLargeUnlessAllowed()
    {
        using var repo = new TempRepo();
        repo.WriteFile("big.txt", string.Concat(Enumerable.Repeat("x\n", BlameOps.MaxLines + 1)));
        var ops = new BlameOps(repo.Runner);

        var limited = await ops.ReadContentAsync(repo.RepoPath, null, "big.txt", cancellationToken: TestContext.Current.CancellationToken);
        var allowed = await ops.ReadContentAsync(repo.RepoPath, null, "big.txt", allowLarge: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(BlameContentKind.TooLarge, limited.Kind);
        Assert.Equal(BlameOps.MaxLines + 1, limited.LineCount);
        Assert.Empty(limited.Lines);
        Assert.Equal(BlameContentKind.Text, allowed.Kind);
        Assert.Equal(BlameOps.MaxLines + 1, allowed.Lines.Count);
    }

    [Fact]
    public async Task ReadPorcelain_ReturnsSameLinesAndLineCountAsContent()
    {
        using var repo = new TempRepo();
        repo.WriteFile("f.txt", "one\ntwo\nthree\n");
        CommitAs(repo, "Ann", "first");
        repo.WriteFile("f.txt", "one\nTWO\nthree\n");
        var head = CommitAs(repo, "Bob", "second");
        var ops = new BlameOps(repo.Runner);

        var porcelain = await ops.ReadPorcelainAsync(repo.RepoPath, head, "f.txt", cancellationToken: TestContext.Current.CancellationToken);
        var content = await ops.ReadContentAsync(repo.RepoPath, head, "f.txt", cancellationToken: TestContext.Current.CancellationToken);
        var streamed = await StreamAsync(repo, head, "f.txt");

        Assert.Equal(content.Lines, porcelain.Lines);
        Assert.Equal(ShaPerLine(streamed, 3), ShaPerLine(porcelain.Entries, 3));
    }
}
