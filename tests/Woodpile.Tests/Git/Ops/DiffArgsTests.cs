using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class DiffArgsTests
{
    [Fact]
    public async Task PartialHunkStage_WorksWithMnemonicPrefix()
    {
        using var repo = new TempRepo();
        repo.Run("config", "--local", "diff.mnemonicPrefix", "true");
        var baseText = string.Join('\n', Enumerable.Range(1, 30).Select(i => $"line {i}")) + "\n";
        repo.WriteFile("file.txt", baseText);
        repo.Commit("Base");
        var lines = baseText.Split('\n').ToList();
        lines[1] = "changed one";
        lines[14] = "changed two";
        repo.WriteFile("file.txt", string.Join('\n', lines));

        var parser = new DiffParser(repo.Runner);
        var diff = (await parser.ReadWorkingDiffAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken)).Single();
        Assert.Equal("file.txt", diff.OldPath);
        Assert.Equal("file.txt", diff.NewPath);
        Assert.Equal(2, diff.Hunks.Count);

        var patch = PatchBuilder.BuildHunk(diff, 0);
        await new IndexOps(repo.Runner).ApplyPatchToIndexAsync(repo.RepoPath, patch, cancellationToken: TestContext.Current.CancellationToken);

        var cached = repo.Run("diff", "--cached").StandardOutput;
        Assert.Contains("changed one", cached);
        Assert.DoesNotContain("changed two", cached);
    }

    [Fact]
    public async Task FolderNamedA_IsNotTruncatedWithNoprefix()
    {
        using var repo = new TempRepo();
        repo.Run("config", "--local", "diff.noprefix", "true");
        repo.WriteFile("a/file.txt", "one\n");
        repo.Commit("Base");
        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("a/file.txt", "two\n");
        repo.Commit("Second");
        var second = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("a/file.txt", "three\n");

        var parser = new DiffParser(repo.Runner);
        var working = Assert.Single(await parser.ReadWorkingDiffAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal("a/file.txt", working.OldPath);
        Assert.Equal("a/file.txt", working.NewPath);

        var commit = Assert.Single(await parser.ReadCommitDiffAsync(repo.RepoPath, second, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal("a/file.txt", commit.OldPath);
        Assert.Equal("a/file.txt", commit.NewPath);

        var comparison = Assert.Single(await parser.ReadComparisonDiffAsync(repo.RepoPath, first, second, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal("a/file.txt", comparison.OldPath);
        Assert.Equal("a/file.txt", comparison.NewPath);
    }

    [Fact]
    public async Task StashDiff_WorksWithMnemonicPrefix()
    {
        using var repo = new TempRepo();
        repo.Run("config", "--local", "diff.mnemonicPrefix", "true");
        repo.WriteFile("tracked.txt", "base\n");
        repo.Commit("Base");
        repo.WriteFile("tracked.txt", "changed\n");
        var operations = new StashOps(repo.Runner);
        await operations.CreateAsync(repo.RepoPath, "Stash", cancellationToken: TestContext.Current.CancellationToken);

        var files = await operations.ReadDiffAsync(repo.RepoPath, "stash@{0}", cancellationToken: TestContext.Current.CancellationToken);

        var file = Assert.Single(files);
        Assert.Equal("tracked.txt", file.OldPath);
        Assert.Equal("tracked.txt", file.NewPath);
    }

    [Fact]
    public async Task BranchDiff_WorksWithMnemonicPrefix()
    {
        using var repo = new TempRepo();
        repo.Run("config", "--local", "diff.mnemonicPrefix", "true");
        repo.WriteFile("file.txt", "base\n");
        repo.Commit("Base");
        repo.Branch("feature");
        repo.Checkout("feature");
        repo.WriteFile("file.txt", "changed\n");
        repo.Commit("Feature change");
        repo.Checkout("main");

        var files = await new WorktreeOps(repo.Runner).ReadBranchDiffAsync(repo.RepoPath, "main", "feature", cancellationToken: TestContext.Current.CancellationToken);

        var file = Assert.Single(files);
        Assert.Equal("file.txt", file.OldPath);
        Assert.Equal("file.txt", file.NewPath);
        Assert.Contains(file.Hunks.SelectMany(hunk => hunk.Lines), line => line.Kind == DiffLineKind.Added && line.Text == "changed");
    }
}
