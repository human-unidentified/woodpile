using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class ConflictPreviewGitTests : IDisposable
{
    private readonly TempRepo _repo = new();

    public void Dispose() => _repo.Dispose();

    [Theory]
    [InlineData("tree\0", 0, 0)]
    [InlineData("tree", 0, 0)]
    [InlineData("tree\0a b.txt\0-файл.txt\0", 1, 2)]
    public void Parse_ReadsTheFiles(string output, int exitCode, int count) =>
        Assert.Equal(count, ConflictPreviewOps.Parse(output, exitCode)?.Files.Count);

    [Theory]
    [InlineData("", 0)]
    [InlineData("tree\0", 1)]
    [InlineData("tree\0a.txt\0", 0)]
    [InlineData("tree\0", 128)]
    public void Parse_RefusesAnyOtherAnswer(string output, int exitCode) =>
        Assert.Null(ConflictPreviewOps.Parse(output, exitCode));

    [Fact]
    public async Task Conflicts_NamesTheFilesAndChangesNothing()
    {
        Commit("base", ("a file.txt", "base"), ("файл.txt", "base"), ("clean.txt", "base"));
        _repo.Run("switch", "--quiet", "-c", "feature");
        Commit("theirs", ("a file.txt", "theirs"), ("файл.txt", "theirs"));
        _repo.Run("switch", "--quiet", "main");
        Commit("ours", ("a file.txt", "ours"), ("файл.txt", "ours"), ("clean.txt", "ours"));
        var before = State();

        var preview = await ReadAsync("HEAD", "feature");

        Assert.Equal(["a file.txt", "файл.txt"], preview!.Files.Order(StringComparer.Ordinal));
        Assert.Equal(before, State());
        Assert.False(File.Exists(Path.Combine(_repo.RepoPath, ".git", "MERGE_HEAD")));
        Assert.Equal("ours", File.ReadAllText(Path.Combine(_repo.RepoPath, "a file.txt")));
    }

    [Fact]
    public async Task CleanMerge_HasNoFiles()
    {
        Commit("base", ("a.txt", "base"));
        _repo.Run("switch", "--quiet", "-c", "feature");
        Commit("theirs", ("b.txt", "theirs"));

        var preview = await ReadAsync("main", "feature");

        Assert.False(preview!.HasConflicts);
    }

    [Fact]
    public async Task UnrelatedHistories_Fail()
    {
        Commit("base", ("a.txt", "base"));
        _repo.Run("switch", "--quiet", "--orphan", "other");
        Commit("other", ("a.txt", "other"));

        await Assert.ThrowsAsync<GitException>(() => ReadAsync("main", "other"));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(32, false)]
    [InlineData(37, false)]
    [InlineData(38, true)]
    public async Task Version_DecidesWhetherGitRuns(int? minor, bool runs)
    {
        Commit("base", ("a.txt", "base"));
        var log = new MemoryCommandLog();
        var version = minor is { } number ? new GitVersion(2, number, 0) : (GitVersion?)null;
        var runner = new GitRunner(_repo.Runner.ExecutablePath, log, version: version);

        var preview = await new ConflictPreviewOps(runner).TryReadAsync(
            _repo.RepoPath, "HEAD", "HEAD", TestContext.Current.CancellationToken);

        Assert.Equal(runs, preview is not null);
        Assert.Equal(runs, log.Entries.Count > 0);
    }

    private Task<ConflictPreview?> ReadAsync(string ours, string theirs) =>
        new ConflictPreviewOps(new GitRunner(_repo.Runner.ExecutablePath, version: new GitVersion(2, 38, 0)))
            .TryReadAsync(_repo.RepoPath, ours, theirs, TestContext.Current.CancellationToken);

    private void Commit(string message, params (string Name, string Text)[] files)
    {
        foreach (var (name, text) in files)
        {
            _repo.WriteFile(name, text);
        }

        _repo.Commit(message);
    }

    private string State() =>
        _repo.Run("for-each-ref").StandardOutput
        + _repo.Run("status", "--porcelain=v2", "--branch").StandardOutput
        + _repo.Run("ls-files", "--stage").StandardOutput;
}
