using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class MergeOpsAmTests : IDisposable
{
    private readonly TempRepo _repo = new();

    public void Dispose() => _repo.Dispose();

    [Fact]
    public async Task Continue_AppliesTheRestOfThePatches()
    {
        var state = await StartConflictingAmAsync("other.txt");
        _repo.WriteFile("file.txt", "resolved");
        _repo.Run("add", "file.txt");

        await Ops().ContinueAsync(_repo.RepoPath, state);

        Assert.Equal(RepoState.Clean, await ReadStateAsync());
        Assert.Equal("Second patch", Subject("HEAD"));
        Assert.Equal("First patch", Subject("HEAD~1"));
    }

    [Fact]
    public async Task Skip_DropsOnlyTheStoppedPatch()
    {
        var state = await StartConflictingAmAsync("other.txt");

        await Ops().SkipAsync(_repo.RepoPath, state);

        Assert.Equal(RepoState.Clean, await ReadStateAsync());
        Assert.Equal("Second patch", Subject("HEAD"));
        Assert.Equal("Main change", Subject("HEAD~1"));
    }

    [Fact]
    public async Task Abort_RestoresTheBranch()
    {
        var state = await StartConflictingAmAsync("other.txt");

        await Ops().AbortAsync(_repo.RepoPath, state);

        Assert.Equal(RepoState.Clean, await ReadStateAsync());
        Assert.Equal("Main change", Subject("HEAD"));
    }

    [Fact]
    public async Task State_IsAmWithThePatchNumber()
    {
        var state = await StartConflictingAmAsync("other.txt");

        var status = await new StatusParser(_repo.Runner).ReadStatusAsync(_repo.RepoPath);

        Assert.Equal(RepoState.ApplyingPatches, state);
        Assert.Equal((1, 2), (status.Operation?.Step, status.Operation?.TotalSteps));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ContinueOrSkip_RefusesWhenALaterPatchReplacesAnIgnoredFile(bool skip)
    {
        var state = await StartConflictingAmAsync("secret.env");
        if (!skip)
        {
            _repo.WriteFile("file.txt", "resolved");
            _repo.Run("add", "file.txt");
        }

        IgnoreAndWrite("secret.env");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => skip
            ? Ops().SkipAsync(_repo.RepoPath, state)
            : Ops().ContinueAsync(_repo.RepoPath, state));

        Assert.Contains("secret.env", exception.Message);
        Assert.Equal("precious", Read("secret.env"));
    }

    [Fact]
    public async Task Abort_RefusesWhenItReplacesAnIgnoredFile()
    {
        _repo.WriteFile("file.txt", "base");
        _repo.WriteFile("secret.env", "tracked");
        _repo.Commit("Base");
        _repo.Branch("feature");
        _repo.Checkout("feature");
        _repo.Run("rm", "--quiet", "secret.env");
        _repo.Commit("Remove the file");
        _repo.WriteFile("file.txt", "feature");
        _repo.Commit("Change");
        var state = await ApplyFeatureAsync();
        IgnoreAndWrite("secret.env");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Ops().AbortAsync(_repo.RepoPath, state));

        Assert.Contains("secret.env", exception.Message);
        Assert.Equal("precious", Read("secret.env"));
    }

    private async Task<RepoState> StartConflictingAmAsync(string secondFile)
    {
        _repo.WriteFile("file.txt", "base");
        _repo.Commit("Base");
        _repo.Branch("feature");
        _repo.Checkout("feature");
        _repo.WriteFile("file.txt", "feature");
        _repo.Commit("First patch");
        _repo.WriteFile(secondFile, "patched");
        _repo.Commit("Second patch");
        return await ApplyFeatureAsync();
    }

    // The patches of "feature" conflict on main, so "git am" stops.
    private async Task<RepoState> ApplyFeatureAsync()
    {
        var patches = Path.Combine(_repo.RepoPath, ".git", "patches");
        _repo.Run("format-patch", "--quiet", "main", "-o", patches);
        _repo.Checkout("main");
        _repo.WriteFile("file.txt", "main");
        _repo.Commit("Main change");
        await _repo.Runner.RunAsync(
            _repo.RepoPath,
            ["am", "--3way", .. Directory.GetFiles(patches).Order()],
            new Woodpile.Git.Running.GitOptions { ThrowOnError = false });
        return await ReadStateAsync();
    }

    private MergeOps Ops() => new(_repo.Runner);

    private Task<RepoState> ReadStateAsync() => MergeSequencerTestHelpers.ReadStateAsync(_repo);

    private string Subject(string commit) => _repo.Run("log", "-1", "--format=%s", commit).StandardOutput.Trim();

    private void IgnoreAndWrite(string name)
    {
        File.AppendAllText(Path.Combine(_repo.RepoPath, ".git", "info", "exclude"), name + "\n");
        _repo.WriteFile(name, "precious");
    }

    private string Read(string name) => File.ReadAllText(Path.Combine(_repo.RepoPath, name));
}
