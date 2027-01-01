using System.Text;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Parsing;

[Trait("Category", "Integration")]
public sealed class DiffSizeLimitGitTests : IDisposable
{
    private const int Limit = 64 * 1024;

    private readonly TempRepo _repo = new();
    private readonly DiffParser _parser;

    public DiffSizeLimitGitTests()
    {
        _repo.Run("config", "core.autocrlf", "false");
        _parser = new DiffParser(_repo.Runner);
    }

    public void Dispose() => _repo.Dispose();

    [Fact]
    public async Task ReadWorkingDiff_StopsAtTheLargeFileAndKeepsWholeFilesBeforeIt()
    {
        StageThreeFiles();

        var files = await _parser.ReadWorkingDiffAsync(_repo.RepoPath, staged: true, maxFileBytes: Limit, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["a.txt", "b.txt"], files.Select(file => file.NewPath));
        Assert.False(files[0].IsTooLarge);
        Assert.Equal("small", files[0].Hunks.Single().Lines[^1].Text);
        Assert.True(files[1].IsTooLarge);
        Assert.Empty(files[1].Hunks);
        Assert.True(files[1].IsNewFile);
        Assert.NotNull(files[1].NewBlobId);
    }

    [Fact]
    public async Task ReadWorkingDiff_WithoutLimit_ReadsAll()
    {
        StageThreeFiles();

        var files = await _parser.ReadWorkingDiffAsync(_repo.RepoPath, staged: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(3, files.Count);
        Assert.DoesNotContain(files, file => file.IsTooLarge);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(-1, true)]
    public async Task ReadWorkingDiff_LimitIsTheSizeOfThePatchOfOneFile(int difference, bool tooLarge)
    {
        _repo.WriteFile("a.txt", Text(100));
        _repo.WriteFile("b.txt", Text(100));
        _repo.Run("add", "-A");
        var patch = _repo.Run("diff", "--cached", "--full-index", "--", "a.txt").StandardOutput;

        var files = await _parser.ReadWorkingDiffAsync(_repo.RepoPath, staged: true, maxFileBytes: Encoding.UTF8.GetByteCount(patch) + difference, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(tooLarge, files[0].IsTooLarge);
        Assert.Equal(tooLarge ? 1 : 2, files.Count);
    }

    [Fact]
    public async Task ReadDiff_OneLongLine_IsTooLarge()
    {
        _repo.WriteFile("min.js", new string('x', 4 * Limit));
        _repo.Run("add", "-A");

        var file = Assert.Single(await _parser.ReadWorkingDiffAsync(_repo.RepoPath, "min.js", staged: true, maxFileBytes: Limit, cancellationToken: TestContext.Current.CancellationToken));

        Assert.True(file.IsTooLarge);
        Assert.Equal("min.js", file.NewPath);
    }

    [Fact]
    public async Task EveryReader_StopsAtTheLimit()
    {
        _repo.WriteFile("big.txt", "base\n");
        _repo.Commit("Base");
        _repo.Run("branch", "base");
        _repo.WriteFile("big.txt", Text(5000));
        _repo.Run("stash", "push");
        var stash = await new StashOps(_repo.Runner).ReadDiffAsync(_repo.RepoPath, "stash@{0}", Limit, cancellationToken: TestContext.Current.CancellationToken);
        _repo.Run("stash", "pop");
        _repo.WriteFile("other.txt", "other\n");
        var unstaged = await _parser.ReadFileDiffAsync(_repo.RepoPath, "other.txt", "big.txt", Limit, TestContext.Current.CancellationToken);
        File.Delete(Path.Combine(_repo.RepoPath, "other.txt"));
        _repo.Commit("Large");

        var commit = await _parser.ReadCommitDiffAsync(_repo.RepoPath, "HEAD", "big.txt", maxFileBytes: Limit, cancellationToken: TestContext.Current.CancellationToken);
        var comparison = await _parser.ReadComparisonDiffAsync(_repo.RepoPath, "base", "HEAD", "big.txt", maxFileBytes: Limit, cancellationToken: TestContext.Current.CancellationToken);
        var branch = await new WorktreeOps(_repo.Runner).ReadBranchDiffAsync(_repo.RepoPath, "base", "HEAD", Limit, cancellationToken: TestContext.Current.CancellationToken);
        using var budget = new PatchReadBudget(maxFileBytes: Limit);
        var bounded = await _parser.ReadCommitDiffBoundedAsync(_repo.RepoPath, "HEAD", budget, cancellationToken: TestContext.Current.CancellationToken);

        Assert.All(
            new[] { stash, unstaged, commit, comparison, branch, bounded.Files },
            files => Assert.True(Assert.Single(files).IsTooLarge));
        Assert.Equal(BoundedDiffStatus.Complete, bounded.Status);
    }

    [Fact]
    public async Task PatchBuilder_RefusesADiffThatIsNotReadInFull()
    {
        StageThreeFiles();
        var file = (await _parser.ReadWorkingDiffAsync(_repo.RepoPath, "b.txt", staged: true, maxFileBytes: Limit, cancellationToken: TestContext.Current.CancellationToken)).Single();

        var error = Assert.Throws<InvalidOperationException>(
            () => PatchBuilder.Build(file, 0, new HashSet<int> { 1 }));

        Assert.Equal(PartialChangeOps.TooLargeReason, error.Message);
    }

    private void StageThreeFiles()
    {
        _repo.WriteFile("a.txt", "small");
        _repo.WriteFile("b.txt", Text(5000));
        _repo.WriteFile("c.txt", "small");
        _repo.Run("add", "-A");
    }

    private static string Text(int lines) =>
        string.Concat(Enumerable.Range(0, lines).Select(i => $"line {i} of a file for the size limit of a diff\n"));
}
