using System.Text;
using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Parsing;

[Trait("Category", "Integration")]
public sealed class DiffParserBoundedGitTests
{
    [Fact]
    public async Task ReadCommitAndComparisonDiffBounded_Complete_MatchesLegacy()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\ntwo\n");
        repo.WriteFile("other.txt", "other\n");
        repo.Commit("Base");
        var first = Sha(repo, "HEAD");
        repo.WriteFile("file.txt", "one\nthree\n");
        repo.Commit("Change");
        var second = Sha(repo, "HEAD");
        var parser = new DiffParser(repo.Runner);

        using (var budget = new PatchReadBudget())
        {
            var bounded = await parser.ReadCommitDiffBoundedAsync(repo.RepoPath, second, budget, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(BoundedDiffStatus.Complete, bounded.Status);
            var legacy = await parser.ReadCommitDiffAsync(repo.RepoPath, second, cancellationToken: TestContext.Current.CancellationToken);
            AssertSameFiles(legacy, bounded.Files);
        }

        using (var budget = new PatchReadBudget())
        {
            var bounded = await parser.ReadComparisonDiffBoundedAsync(repo.RepoPath, first, second, budget, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(BoundedDiffStatus.Complete, bounded.Status);
            var legacy = await parser.ReadComparisonDiffAsync(repo.RepoPath, first, second, cancellationToken: TestContext.Current.CancellationToken);
            AssertSameFiles(legacy, bounded.Files);
        }

        using (var budget = new PatchReadBudget())
        {
            var bounded = await parser.ReadCommitDiffBoundedAsync(repo.RepoPath, second, budget, whitespace: DiffWhitespace.IgnoreAll, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(BoundedDiffStatus.Complete, bounded.Status);
            Assert.All(bounded.Files, file => Assert.True(file.IgnoresWhitespace));
            var legacy = await parser.ReadCommitDiffAsync(repo.RepoPath, second, whitespace: DiffWhitespace.IgnoreAll, cancellationToken: TestContext.Current.CancellationToken);
            AssertSameFiles(legacy, bounded.Files);
        }
    }

    [Fact]
    public async Task ReadCommitDiffBounded_RootWithoutPathspec_MatchesLegacy()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.WriteFile("dir/b.txt", "two\n");
        repo.Commit("Root");
        var root = Sha(repo, "HEAD");
        var parser = new DiffParser(repo.Runner);
        var legacy = await parser.ReadCommitDiffAsync(repo.RepoPath, root, cancellationToken: TestContext.Current.CancellationToken);

        using (var budget = new PatchReadBudget())
        {
            var result = await parser.ReadCommitDiffBoundedAsync(repo.RepoPath, root, budget, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(BoundedDiffStatus.Complete, result.Status);
            AssertSameFiles(legacy, result.Files);
            Assert.Equal(2, result.Files.Count);
        }

        using (var budget = new PatchReadBudget())
        {
            var result = await parser.ReadCommitDiffBoundedAsync(repo.RepoPath, root, budget, path: string.Empty, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(BoundedDiffStatus.Complete, result.Status);
            AssertSameFiles(legacy, result.Files);
        }
    }

    [Fact]
    public async Task ReadBoundedDiffs_RenameWithOldPath_UsesBothPaths()
    {
        using var repo = new TempRepo();
        repo.WriteFile("old name.txt", "one\ntwo\nthree\nfour\nfive\nsix\nseven\n");
        repo.Commit("Base");
        var first = Sha(repo, "HEAD");
        repo.Run("mv", "old name.txt", "new name.txt");
        repo.WriteFile("new name.txt", "one\ntwo\nthree\nfour\nfive\nsix\nchanged\n");
        repo.Commit("Rename and edit");
        var second = Sha(repo, "HEAD");
        var parser = new DiffParser(repo.Runner);

        using (var budget = new PatchReadBudget())
        {
            var bounded = await parser.ReadCommitDiffBoundedAsync(repo.RepoPath, second, budget, "new name.txt", "old name.txt", cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(BoundedDiffStatus.Complete, bounded.Status);
            var file = Assert.Single(bounded.Files);
            Assert.True(file.IsRenamed);
            Assert.Equal("old name.txt", file.OldPath);
            Assert.Equal("new name.txt", file.NewPath);
            var legacy = await parser.ReadCommitDiffAsync(repo.RepoPath, second, "new name.txt", "old name.txt", cancellationToken: TestContext.Current.CancellationToken);
            AssertSameFiles(legacy, bounded.Files);
        }

        using (var budget = new PatchReadBudget())
        {
            var bounded = await parser.ReadComparisonDiffBoundedAsync(repo.RepoPath, first, second, budget, "new name.txt", "old name.txt", cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(BoundedDiffStatus.Complete, bounded.Status);
            var legacy = await parser.ReadComparisonDiffAsync(repo.RepoPath, first, second, "new name.txt", "old name.txt", cancellationToken: TestContext.Current.CancellationToken);
            AssertSameFiles(legacy, bounded.Files);
        }
    }

    [Fact]
    public async Task ReadCommitDiffBounded_Merge_UsesFirstParent()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "base\n");
        repo.Commit("Base");
        repo.Run("checkout", "--quiet", "-b", "side");
        repo.WriteFile("a.txt", "side\n");
        repo.Commit("Side");
        repo.Checkout("main");
        repo.WriteFile("other.txt", "main\n");
        repo.Commit("Main");
        repo.Run("merge", "--no-ff", "--quiet", "-m", "Merge side", "side");
        var merge = Sha(repo, "HEAD");
        var parser = new DiffParser(repo.Runner);
        using var budget = new PatchReadBudget();

        var bounded = await parser.ReadCommitDiffBoundedAsync(repo.RepoPath, merge, budget, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(BoundedDiffStatus.Complete, bounded.Status);
        var legacy = await parser.ReadCommitDiffAsync(repo.RepoPath, merge, cancellationToken: TestContext.Current.CancellationToken);
        AssertSameFiles(legacy, bounded.Files);
        var file = Assert.Single(bounded.Files);
        Assert.Equal("a.txt", file.NewPath);
        Assert.Contains(
            file.Hunks.SelectMany(hunk => hunk.Lines),
            line => line.Kind == DiffLineKind.Added && line.Text == "side");
    }

    [Fact]
    public async Task ReadCommitDiffBounded_PreservesBinaryCrlfNoNewlineAndNonUtf8()
    {
        using var repo = new TempRepo();
        var binary = Path.Combine(repo.RepoPath, "image.bin");
        var crlf = Path.Combine(repo.RepoPath, "crlf.txt");
        var noNewline = Path.Combine(repo.RepoPath, "no-newline.txt");
        var cp1251 = Path.Combine(repo.RepoPath, "cp1251.txt");
        File.WriteAllBytes(binary, [0, 1, 2, 3, 255]);
        File.WriteAllBytes(crlf, Encoding.ASCII.GetBytes("one\r\ntwo\r\n"));
        File.WriteAllBytes(noNewline, Encoding.ASCII.GetBytes("one\ntwo"));
        File.WriteAllBytes(cp1251, [0xCF, 0xF0, 0xE8, 0xE2, 0xE5, 0xF2, (byte)'\n']);
        repo.Commit("Base");
        File.WriteAllBytes(binary, [0, 4, 5, 6, 255]);
        File.WriteAllBytes(crlf, Encoding.ASCII.GetBytes("one\r\nthree\r\n"));
        File.WriteAllBytes(noNewline, Encoding.ASCII.GetBytes("one\nthree"));
        File.WriteAllBytes(cp1251, [0xCF, 0xF0, 0xE8, 0xE2, 0xE5, 0xF2, (byte)'\n', (byte)'!', (byte)'\n']);
        repo.Commit("Change all");
        var head = Sha(repo, "HEAD");
        var parser = new DiffParser(repo.Runner);
        using var budget = new PatchReadBudget();

        var bounded = await parser.ReadCommitDiffBoundedAsync(repo.RepoPath, head, budget, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(BoundedDiffStatus.Complete, bounded.Status);
        var legacy = await parser.ReadCommitDiffAsync(repo.RepoPath, head, cancellationToken: TestContext.Current.CancellationToken);
        AssertSameFiles(legacy, bounded.Files);
        Assert.True(bounded.Files.Single(file => file.NewPath == "image.bin").IsBinary);
        var crlfFile = bounded.Files.Single(file => file.NewPath == "crlf.txt");
        Assert.Contains(
            crlfFile.Hunks.SelectMany(hunk => hunk.Lines),
            line => line.Kind == DiffLineKind.Added && line.Text == "three\r");
        var noNewlineFile = bounded.Files.Single(file => file.NewPath == "no-newline.txt");
        Assert.Contains(
            noNewlineFile.Hunks.SelectMany(hunk => hunk.Lines),
            line => line.Kind == DiffLineKind.Added && line.NoNewline);
        Assert.True(bounded.Files.Single(file => file.NewPath == "cp1251.txt").HasDecodingErrors);
    }

    [Fact]
    public async Task ReadCommitDiffBounded_OutputCap_ExactAndSharedBudget()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\ntwo\nthree\n");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "one\nchanged\nthree\n");
        repo.Commit("Change");
        var head = Sha(repo, "HEAD");
        var parser = new DiffParser(repo.Runner);
        var length = await MeasureCommitPatchBytesAsync(repo, head);

        using (var budget = new PatchReadBudget(maxOutputBytes: length))
        {
            var result = await parser.ReadCommitDiffBoundedAsync(repo.RepoPath, head, budget, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(BoundedDiffStatus.Complete, result.Status);
            Assert.NotEmpty(result.Files);
            Assert.Equal(length, budget.UsedOutputBytes);
        }

        using (var budget = new PatchReadBudget(maxOutputBytes: length - 1))
        {
            var result = await parser.ReadCommitDiffBoundedAsync(repo.RepoPath, head, budget, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(BoundedDiffStatus.LimitExceeded, result.Status);
            Assert.Empty(result.Files);
            Assert.True(budget.IsExhausted);
        }

        using (var budget = new PatchReadBudget(maxOutputBytes: length + 1))
        {
            var first = await parser.ReadCommitDiffBoundedAsync(repo.RepoPath, head, budget, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(BoundedDiffStatus.Complete, first.Status);
            Assert.False(budget.IsExhausted);

            var second = await parser.ReadCommitDiffBoundedAsync(repo.RepoPath, head, budget, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(BoundedDiffStatus.LimitExceeded, second.Status);
            Assert.Empty(second.Files);
            Assert.True(budget.IsExhausted);
        }
    }

    [Fact]
    public async Task ReadCommitDiffBounded_LineCapExceeded_ReturnsLimitWithoutPartialFiles()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "start\n");
        repo.Commit("Base");
        repo.WriteFile("file.txt", new string('a', 4096) + "\n");
        repo.Commit("Long line");
        var head = Sha(repo, "HEAD");
        var parser = new DiffParser(repo.Runner);
        using var budget = new PatchReadBudget(maxOutputBytes: 1024 * 1024, maxLineBytes: 128);

        var result = await parser.ReadCommitDiffBoundedAsync(repo.RepoPath, head, budget, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(BoundedDiffStatus.LimitExceeded, result.Status);
        Assert.Empty(result.Files);
        Assert.True(budget.IsExhausted);
        Assert.False(budget.IsTimedOut);
    }

    [Fact]
    public async Task ReadCommitDiffBounded_Limit_MarksBudgetTerminalWithoutAnotherProcess()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\ntwo\nthree\n");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "one\nchanged\nthree\n");
        repo.Commit("Change");
        var head = Sha(repo, "HEAD");
        var log = new MemoryCommandLog();
        var parser = new DiffParser(new GitRunner(repo.Runner.ExecutablePath, log));
        using var budget = new PatchReadBudget(maxOutputBytes: 16, maxLineBytes: 4096);

        var first = await parser.ReadCommitDiffBoundedAsync(repo.RepoPath, head, budget, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(BoundedDiffStatus.LimitExceeded, first.Status);
        Assert.Empty(first.Files);
        Assert.True(budget.IsExhausted);
        Assert.Equal("Diff input limit exceeded", Assert.Single(log.Entries).Error);

        var second = await parser.ReadCommitDiffBoundedAsync(repo.RepoPath, head, budget, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(BoundedDiffStatus.LimitExceeded, second.Status);
        Assert.Empty(second.Files);
        Assert.Single(log.Entries);
    }

    [Fact]
    public async Task ReadCommitDiffBounded_ExpiredDeadline_ReturnsTimedOutWithoutProcess()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("Base");
        var log = new MemoryCommandLog();
        var parser = new DiffParser(new GitRunner(repo.Runner.ExecutablePath, log));
        using var budget = new PatchReadBudget(timeout: TimeSpan.FromMilliseconds(50));
        await WaitForTimeoutAsync(budget);

        var first = await parser.ReadCommitDiffBoundedAsync(repo.RepoPath, "HEAD", budget, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(BoundedDiffStatus.TimedOut, first.Status);
        Assert.Empty(first.Files);
        Assert.True(budget.IsTimedOut);

        var second = await parser.ReadCommitDiffBoundedAsync(repo.RepoPath, "HEAD", budget, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(BoundedDiffStatus.TimedOut, second.Status);
        Assert.Empty(second.Files);
        Assert.Empty(log.Entries);
    }

    [Fact]
    public async Task ReadCommitDiffBounded_CallerCancellation_ThrowsAndBeatsTimeout()
    {
        using var repo = new TempRepo();
        var parser = new DiffParser(repo.Runner);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        using var budget = new PatchReadBudget();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => parser.ReadCommitDiffBoundedAsync(
                repo.RepoPath,
                "HEAD",
                budget,
                cancellationToken: cancelled.Token));

        using var expired = new PatchReadBudget(timeout: TimeSpan.FromMilliseconds(50));
        await WaitForTimeoutAsync(expired);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => parser.ReadCommitDiffBoundedAsync(
                repo.RepoPath,
                "HEAD",
                expired,
                cancellationToken: cancelled.Token));
    }

    [Fact]
    public async Task ReadCommitDiffBounded_GitError_ThrowsGitException()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("Base");
        var parser = new DiffParser(repo.Runner);
        using var budget = new PatchReadBudget();

        var exception = await Assert.ThrowsAsync<GitException>(
            () => parser.ReadCommitDiffBoundedAsync(repo.RepoPath, "0000000000000000000000000000000000000000", budget, cancellationToken: TestContext.Current.CancellationToken));

        Assert.NotEqual(0, exception.ExitCode);
    }

    private static string Sha(TempRepo repo, string revision) =>
        repo.Run("rev-parse", revision).StandardOutput.Trim();

    private static async Task<int> MeasureCommitPatchBytesAsync(TempRepo repo, string sha)
    {
        List<string> arguments =
        [
            "show",
            "--no-show-signature",
            "--encoding=UTF-8",
            "--format=",
            "--patch",
            ..DiffArgs.Patch,
            "--diff-merges=first-parent",
            "-M",
            sha,
        ];
        using var output = new MemoryStream();
        await repo.Runner.RunToStreamAsync(
            repo.RepoPath,
            arguments,
            output,
            new GitOptions { BackgroundRead = true });
        return (int)output.Length;
    }

    private static void AssertSameFiles(IReadOnlyList<DiffFile> expected, IReadOnlyList<DiffFile> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            var left = expected[i];
            var right = actual[i];
            Assert.True(left.HasSameContent(right));
            Assert.Equal(left.HasDecodingErrors, right.HasDecodingErrors);
            Assert.Equal(left.OldBlobId, right.OldBlobId);
            Assert.Equal(left.NewBlobId, right.NewBlobId);
            Assert.Equal(left.IgnoresWhitespace, right.IgnoresWhitespace);
            Assert.Equal(left.ChangesMode, right.ChangesMode);
            Assert.Equal(left.IsTypeChange, right.IsTypeChange);
        }
    }

    private static async Task WaitForTimeoutAsync(PatchReadBudget budget)
    {
        var timedOut = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = budget.TimeoutToken.Register(() => timedOut.TrySetResult());
        await timedOut.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(budget.IsTimedOut);
    }
}
