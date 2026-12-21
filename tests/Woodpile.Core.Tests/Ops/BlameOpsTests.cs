using Woodpile.Core.Tests.Fixtures;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;

namespace Woodpile.Core.Tests.Ops;

public sealed class BlameOpsTests
{
    [Fact]
    public async Task Stream_ThreeAuthors_AssignsEachLineToItsCommit()
    {
        using var repo = new TempRepo();
        repo.WriteFile("f.txt", "a1\na2\n");
        var first = CommitAs(repo, "Ann", "first");
        repo.WriteFile("f.txt", "a1\na2\nb1\nb2\n");
        var second = CommitAs(repo, "Bob", "second");
        repo.WriteFile("f.txt", "a1\nc1\nb1\nb2\n");
        var third = CommitAs(repo, "Cid", "third");

        var entries = await StreamAsync(repo, third, "f.txt");

        Assert.Equal([first, third, second, second], ShaPerLine(entries, 4));
        Assert.Equal(2, entries.Single(e => e.Commit.Sha == second).LineCount);
        Assert.Equal("Cid", entries.First(e => e.Commit.Sha == third).Commit.AuthorName);
        Assert.True(entries.Single(e => e.Commit.Sha == first && e.FinalLine == 1).Commit.IsBoundary);
    }

    [Fact]
    public async Task Stream_YieldsNewerCommitsBeforeOlderOnes()
    {
        using var repo = new TempRepo();
        repo.WriteFile("f.txt", "one\n");
        var first = CommitAs(repo, "Ann", "first");
        repo.WriteFile("f.txt", "one\ntwo\n");
        var second = CommitAs(repo, "Bob", "second");
        repo.WriteFile("f.txt", "one\ntwo\nthree\n");
        var third = CommitAs(repo, "Cid", "third");

        var entries = await StreamAsync(repo, third, "f.txt");

        Assert.Equal([third, second, first], entries.Select(e => e.Commit.Sha));
    }

    [Fact]
    public async Task Stream_RenamedFile_PointsToOldPathAndStepBackWorks()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\ntwo\nthree\nfour\n");
        var first = CommitAs(repo, "Ann", "first");
        repo.Run("mv", "a.txt", "b.txt");
        repo.WriteFile("b.txt", "one\ntwo\nTHREE\nfour\n");
        var second = CommitAs(repo, "Bob", "rename and edit");

        var entries = await StreamAsync(repo, second, "b.txt");

        Assert.Equal([first, first, second, first], ShaPerLine(entries, 4));
        var edited = entries.Single(e => e.Commit.Sha == second).Commit;
        Assert.Equal(first, edited.PreviousSha);
        Assert.Equal("a.txt", edited.PreviousPath);
        Assert.Equal("a.txt", entries.First(e => e.Commit.Sha == first).Commit.Path);

        var older = await StreamAsync(repo, edited.PreviousSha!, edited.PreviousPath!);
        Assert.Equal([first, first, first, first], ShaPerLine(older, 4));
    }

    [Fact]
    public async Task Stream_WorkingCopy_MarksStagedAndUnstagedLinesAsUncommitted()
    {
        using var repo = new TempRepo();
        repo.WriteFile("f.txt", "1\n2\n3\n4\n5\n");
        var first = CommitAs(repo, "Ann", "first");
        repo.WriteFile("f.txt", "1\nTWO\n3\n4\n5\n");
        repo.Run("add", "f.txt");
        repo.WriteFile("f.txt", "1\nTWO\n3\nFOUR\n5\n");

        var entries = await StreamAsync(repo, null, "f.txt");

        var uncommitted = entries.Where(e => e.Commit.IsUncommitted).ToList();
        Assert.Equal([2, 4], uncommitted.Select(e => e.FinalLine).Order());
        Assert.Equal(new string('0', first.Length), uncommitted[0].Commit.Sha);
        Assert.Equal([first, "0", first, "0", first], ShaPerLine(entries, 5).Select(s => s == first ? s : "0"));
    }

    [Fact]
    public async Task ReadContent_CrLfFileWithAutoCrLf_HasSameLineCountAsGit()
    {
        using var repo = new TempRepo();
        repo.Run("config", "--local", "core.autocrlf", "true");
        repo.WriteFile("f.txt", "one\r\ntwo\r\nthree\r\n");
        CommitAs(repo, "Ann", "first");

        var content = await new BlameOps(repo.Runner).ReadContentAsync(repo.RepoPath, null, "f.txt");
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

        var content = await new BlameOps(repo.Runner).ReadContentAsync(repo.RepoPath, sha, "f.txt");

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

        var committed = await ops.ReadContentAsync(repo.RepoPath, sha, "b.bin");
        var onDisk = await ops.ReadContentAsync(repo.RepoPath, null, "b.bin");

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

        Assert.Equal(BlameContentKind.Empty, (await ops.ReadContentAsync(repo.RepoPath, sha, "e.txt")).Kind);
        Assert.Equal(BlameContentKind.Empty, (await ops.ReadContentAsync(repo.RepoPath, null, "e.txt")).Kind);
        Assert.Empty(await StreamAsync(repo, sha, "e.txt"));
    }

    [Fact]
    public async Task ReadContent_NoTrailingNewline_KeepsLastLine()
    {
        using var repo = new TempRepo();
        repo.WriteFile("f.txt", "one\ntwo");
        var sha = CommitAs(repo, "Ann", "first");

        var content = await new BlameOps(repo.Runner).ReadContentAsync(repo.RepoPath, sha, "f.txt");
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

        var limited = await ops.ReadContentAsync(repo.RepoPath, null, "big.txt");
        var allowed = await ops.ReadContentAsync(repo.RepoPath, null, "big.txt", allowLarge: true);

        Assert.Equal(BlameContentKind.TooLarge, limited.Kind);
        Assert.Equal(BlameOps.MaxLines + 1, limited.LineCount);
        Assert.Empty(limited.Lines);
        Assert.Equal(BlameContentKind.Text, allowed.Kind);
        Assert.Equal(BlameOps.MaxLines + 1, allowed.Lines.Count);
    }

    [Fact]
    public async Task Stream_PathWithSpaceAndCyrillic_IsAnnotated()
    {
        using var repo = new TempRepo();
        repo.WriteFile("папка/файл с пробелом.txt", "один\nдва\n");
        var sha = CommitAs(repo, "Ann", "first");
        repo.WriteFile("папка/файл с пробелом.txt", "один\nтри\n");
        var second = CommitAs(repo, "Bob", "second");

        var entries = await StreamAsync(repo, second, "папка/файл с пробелом.txt");
        var content = await new BlameOps(repo.Runner).ReadContentAsync(repo.RepoPath, second, "папка/файл с пробелом.txt");

        Assert.Equal([sha, second], ShaPerLine(entries, 2));
        Assert.Equal("папка/файл с пробелом.txt", entries[0].Commit.Path);
        Assert.Equal(["один", "три"], content.Lines);
    }

    [Fact]
    public async Task Stream_PathWithQuote_IsDecoded()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // Windows does not allow a double quote in a file name.
        }

        using var repo = new TempRepo();
        repo.WriteFile("say \"hi\".txt", "one\n");
        var sha = CommitAs(repo, "Ann", "first");

        var entries = await StreamAsync(repo, sha, "say \"hi\".txt");

        Assert.Equal("say \"hi\".txt", Assert.Single(entries).Commit.Path);
    }

    [Fact]
    public async Task Stream_IgnoreWhitespace_BlamesIndentChangeOnOldCommitOnlyWithFlag()
    {
        using var repo = new TempRepo();
        repo.WriteFile("f.txt", "{\n    call();\n}\n");
        var first = CommitAs(repo, "Ann", "first");
        repo.WriteFile("f.txt", "{\n        call();\n}\n");
        var second = CommitAs(repo, "Bob", "indent");

        var plain = await StreamAsync(repo, second, "f.txt");
        var ignoring = await StreamAsync(repo, second, "f.txt", new BlameOptions { IgnoreWhitespace = true });

        Assert.Equal(second, ShaPerLine(plain, 3)[1]);
        Assert.Equal(first, ShaPerLine(ignoring, 3)[1]);
    }

    [Fact]
    public async Task Stream_DetectMovedLines_AttributesMovedBlockToOriginalCommit()
    {
        using var repo = new TempRepo();
        // git detects a moved block only when it has at least 20 alphanumeric characters.
        repo.WriteFile("f.txt", "alphaalphaalpha\nbetabetabeta\ngammagammagamma\ndeltadeltadelta\nepsilonepsilon\nzetazetazeta\n");
        var first = CommitAs(repo, "Ann", "first");
        repo.WriteFile("f.txt", "gammagammagamma\ndeltadeltadelta\nepsilonepsilon\nzetazetazeta\nalphaalphaalpha\nbetabetabeta\n");
        var second = CommitAs(repo, "Bob", "move");

        var plain = await StreamAsync(repo, second, "f.txt");
        var moved = await StreamAsync(repo, second, "f.txt", new BlameOptions { DetectMovedLines = true });

        Assert.Contains(second, ShaPerLine(plain, 6));
        Assert.All(ShaPerLine(moved, 6), sha => Assert.Equal(first, sha));
    }

    [Fact]
    public async Task Stream_IgnoreRevsFile_AppliesConfigUnlessDisabled()
    {
        using var repo = new TempRepo();
        repo.WriteFile("f.txt", "a  b\n");
        var first = CommitAs(repo, "Ann", "first");
        repo.WriteFile("f.txt", "a b\n");
        var format = CommitAs(repo, "Bob", "format");
        repo.WriteFile(".git-blame-ignore-revs", format + "\n");
        repo.Run("config", "--local", "blame.ignoreRevsFile", ".git-blame-ignore-revs");

        var applied = await StreamAsync(repo, format, "f.txt");
        var disabled = await StreamAsync(repo, format, "f.txt", new BlameOptions { DisableIgnoreRevsFile = true });

        Assert.Equal([first], ShaPerLine(applied, 1));
        Assert.Equal([format], ShaPerLine(disabled, 1));
    }

    [Fact]
    public async Task Stream_MissingIgnoreRevsFile_FailsWithGitException()
    {
        using var repo = new TempRepo();
        repo.WriteFile("f.txt", "one\n");
        var sha = CommitAs(repo, "Ann", "first");
        repo.Run("config", "--local", "blame.ignoreRevsFile", "no-such-file");

        var failure = await Assert.ThrowsAsync<GitException>(() => StreamAsync(repo, sha, "f.txt"));
        // git 2.56.1 reads the file while it reads the config, so "--ignore-revs-file ''" does not help.
        var disabled = await Assert.ThrowsAsync<GitException>(() =>
            StreamAsync(repo, sha, "f.txt", new BlameOptions { DisableIgnoreRevsFile = true }));

        Assert.Contains("no-such-file", failure.StandardError);
        Assert.Contains("no-such-file", disabled.StandardError);
    }

    [Fact]
    public async Task Stream_CancelledAfterFirstEntry_ThrowsOperationCanceled()
    {
        using var repo = new TempRepo();
        repo.WriteFile("f.txt", "one\n");
        CommitAs(repo, "Ann", "first");
        repo.WriteFile("f.txt", "one\ntwo\n");
        CommitAs(repo, "Bob", "second");
        repo.WriteFile("f.txt", "one\ntwo\nthree\n");
        var head = CommitAs(repo, "Cid", "third");
        using var source = new CancellationTokenSource();
        var received = 0;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var entry in new BlameOps(repo.Runner)
                .StreamAsync(repo.RepoPath, head, "f.txt", null, source.Token))
            {
                received++;
                source.Cancel();
            }
        });

        Assert.Equal(1, received);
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

        var porcelain = await ops.ReadPorcelainAsync(repo.RepoPath, head, "f.txt");
        var content = await ops.ReadContentAsync(repo.RepoPath, head, "f.txt");
        var streamed = await StreamAsync(repo, head, "f.txt");

        Assert.Equal(content.Lines, porcelain.Lines);
        Assert.Equal(ShaPerLine(streamed, 3), ShaPerLine(porcelain.Entries, 3));
    }

    private static string CommitAs(TempRepo repo, string author, string message)
    {
        repo.Run("add", "-A");
        repo.Run("-c", $"user.name={author}", "-c", $"user.email={author.ToLowerInvariant()}@example.invalid", "commit", "--quiet", "-m", message);
        return repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
    }

    private static async Task<List<BlameEntry>> StreamAsync(
        TempRepo repo,
        string? sha,
        string path,
        BlameOptions? options = null)
    {
        var entries = new List<BlameEntry>();
        await foreach (var entry in new BlameOps(repo.Runner).StreamAsync(repo.RepoPath, sha, path, options))
        {
            entries.Add(entry);
        }

        return entries;
    }

    private static string[] ShaPerLine(IEnumerable<BlameEntry> entries, int lineCount)
    {
        var result = new string[lineCount];
        foreach (var entry in entries)
        {
            for (var i = 0; i < entry.LineCount; i++)
            {
                result[entry.FinalLine - 1 + i] = entry.Commit.Sha;
            }
        }

        return result;
    }

    private sealed class RecordingLog : ICommandLog
    {
        public List<CommandLogEntry> Entries { get; } = [];

        public void Log(CommandLogEntry entry) => Entries.Add(entry);
    }
}
