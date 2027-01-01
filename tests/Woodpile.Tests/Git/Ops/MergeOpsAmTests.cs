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

        await Ops().ContinueAsync(_repo.RepoPath, state, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(RepoState.Clean, await ReadStateAsync());
        Assert.Equal("Second patch", Subject("HEAD"));
        Assert.Equal("First patch", Subject("HEAD~1"));
    }

    [Fact]
    public async Task Skip_DropsOnlyTheStoppedPatch()
    {
        var state = await StartConflictingAmAsync("other.txt");

        await Ops().SkipAsync(_repo.RepoPath, state, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(RepoState.Clean, await ReadStateAsync());
        Assert.Equal("Second patch", Subject("HEAD"));
        Assert.Equal("Main change", Subject("HEAD~1"));
    }

    [Fact]
    public async Task Abort_RestoresTheBranch()
    {
        var state = await StartConflictingAmAsync("other.txt");

        await Ops().AbortAsync(_repo.RepoPath, state, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(RepoState.Clean, await ReadStateAsync());
        Assert.Equal("Main change", Subject("HEAD"));
    }

    [Fact]
    public async Task State_IsAmWithThePatchNumber()
    {
        var state = await StartConflictingAmAsync("other.txt");

        var status = await new StatusParser(_repo.Runner).ReadStatusAsync(_repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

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
            ? Ops().SkipAsync(_repo.RepoPath, state, cancellationToken: TestContext.Current.CancellationToken) : Ops().ContinueAsync(_repo.RepoPath, state, cancellationToken: TestContext.Current.CancellationToken));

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

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Ops().AbortAsync(_repo.RepoPath, state, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("secret.env", exception.Message);
        Assert.Equal("precious", Read("secret.env"));
    }

    [Theory]
    [InlineData("base64")]
    [InlineData("-p2")]
    public async Task Skip_ReadsALaterPatchTheWayGitAmDoes(string form)
    {
        var state = await StartConflictingAmAsync(
            "secret.env",
            form == "-p2" ? ["--src-prefix=a/x/", "--dst-prefix=b/x/"] : [],
            form == "-p2" ? [form] : [],
            form == "base64" ? EncodeBody : null);
        IgnoreAndWrite("secret.env");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Ops().SkipAsync(_repo.RepoPath, state, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("secret.env", exception.Message);
        Assert.Equal("precious", Read("secret.env"));
    }

    [Fact]
    public async Task Continue_AllowsALaterPatchToDeleteAFile()
    {
        _repo.WriteFile("file.txt", "base");
        _repo.WriteFile("old.cfg", "tracked");
        _repo.Commit("Base");
        _repo.Branch("feature");
        _repo.Checkout("feature");
        _repo.WriteFile("file.txt", "feature");
        _repo.Commit("Change");
        _repo.Run("rm", "--quiet", "old.cfg");
        _repo.Commit("Remove");
        var patches = FormatPatches([]);
        _repo.Checkout("main");
        _repo.Run("rm", "--quiet", "old.cfg");
        _repo.WriteFile("file.txt", "main");
        _repo.Commit("Untrack");
        IgnoreAndWrite("old.cfg");
        var state = await ApplyAsync(patches, []);
        _repo.WriteFile("file.txt", "resolved");
        _repo.Run("add", "file.txt");

        await Ops().ContinueAsync(_repo.RepoPath, state, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(RepoState.Clean, await ReadStateAsync());
        Assert.Equal("precious", Read("old.cfg"));
    }

    [Fact]
    public async Task Continue_SaysToSkipWhenNothingIsStaged()
    {
        var state = await StartConflictingAmAsync("other.txt");
        _repo.Run("checkout", "HEAD", "--", "file.txt");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Ops().ContinueAsync(_repo.RepoPath, state, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("Use Skip", exception.Message);
    }

    [Fact]
    public async Task Abort_AfterAManualCommitOnlyEndsTheAm()
    {
        _repo.WriteFile("file.txt", "base");
        _repo.WriteFile("secret.env", "tracked");
        _repo.Commit("Base");
        _repo.Branch("feature");
        _repo.Checkout("feature");
        _repo.Run("rm", "--quiet", "secret.env");
        _repo.Commit("Remove");
        _repo.WriteFile("file.txt", "feature");
        _repo.Commit("Change");
        var state = await ApplyFeatureAsync();
        IgnoreAndWrite("secret.env");
        _repo.WriteFile("file.txt", "resolved");
        _repo.Run("add", "file.txt");
        _repo.Run("commit", "-qm", "manual");

        await Ops().AbortAsync(_repo.RepoPath, state, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(RepoState.Clean, await ReadStateAsync());
        Assert.Equal("manual", Subject("HEAD"));
        Assert.Equal("precious", Read("secret.env"));
    }

    [Fact]
    public async Task Skip_WorksOnABranchWithNoCommits()
    {
        _repo.WriteFile("file.txt", "base");
        _repo.Commit("Base");
        _repo.Branch("feature");
        _repo.Checkout("feature");
        _repo.WriteFile("file.txt", "feature");
        _repo.Commit("Change");
        var patches = FormatPatches([]);
        _repo.Run("checkout", "--quiet", "--orphan", "fresh");
        _repo.Run("rm", "--quiet", "-rf", ".");
        var state = await ApplyAsync(patches, []);

        await Ops().SkipAsync(_repo.RepoPath, state, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(RepoState.Clean, await ReadStateAsync());
    }

    [Fact]
    public async Task Abort_ReadsOrigHeadWithReftable()
    {
        _repo.WriteFile("file.txt", "base");
        _repo.WriteFile("secret.env", "tracked");
        _repo.Commit("Base");
        _repo.Run("refs", "migrate", "--ref-format=reftable");
        _repo.Branch("feature");
        _repo.Checkout("feature");
        _repo.Run("rm", "--quiet", "secret.env");
        _repo.Commit("Remove");
        _repo.WriteFile("file.txt", "feature");
        _repo.Commit("Change");
        var state = await ApplyFeatureAsync();
        IgnoreAndWrite("secret.env");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Ops().AbortAsync(_repo.RepoPath, state, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("secret.env", exception.Message);
        Assert.Equal("precious", Read("secret.env"));
    }

    private static void EncodeBody(string patch)
    {
        var parts = File.ReadAllText(patch).Split("\n\n", 2);
        var body = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(parts[1]));
        File.WriteAllText(patch, $"{parts[0]}\nContent-Transfer-Encoding: base64\n\n{body}\n");
    }

    private async Task<RepoState> StartConflictingAmAsync(
        string secondFile,
        string[]? formatOptions = null,
        string[]? amOptions = null,
        Action<string>? rewriteLast = null)
    {
        _repo.WriteFile("file.txt", "base");
        _repo.Commit("Base");
        _repo.Branch("feature");
        _repo.Checkout("feature");
        _repo.WriteFile("file.txt", "feature");
        _repo.Commit("First patch");
        _repo.WriteFile(secondFile, "patched");
        _repo.Commit("Second patch");
        return await ApplyFeatureAsync(formatOptions, amOptions, rewriteLast);
    }

    // The patches of "feature" conflict on main, so "git am" stops.
    private async Task<RepoState> ApplyFeatureAsync(
        string[]? formatOptions = null,
        string[]? amOptions = null,
        Action<string>? rewriteLast = null)
    {
        var patches = FormatPatches(formatOptions ?? []);
        rewriteLast?.Invoke(patches[^1]);
        _repo.Checkout("main");
        _repo.WriteFile("file.txt", "main");
        _repo.Commit("Main change");
        return await ApplyAsync(patches, amOptions ?? []);
    }

    private string[] FormatPatches(string[] options)
    {
        var folder = Path.Combine(_repo.RepoPath, ".git", "patches");
        _repo.Run(["format-patch", "--quiet", "main", "-o", folder, .. options]);
        return Directory.GetFiles(folder).Order().ToArray();
    }

    private async Task<RepoState> ApplyAsync(string[] patches, string[] options)
    {
        await _repo.Runner.RunAsync(
            _repo.RepoPath,
            ["am", "--3way", .. options, .. patches],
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
