using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class BranchCompareOpsTests
{
    [Fact]
    public async Task DivergedBranches_ListBothSidesAndSelectedBranchFileChanges()
    {
        using var repo = new TempRepo();
        repo.WriteFile("base.txt", "base\n");
        repo.Commit("Base");
        var baseSha = Head(repo);
        repo.Run("switch", "--quiet", "-c", "feature");
        repo.WriteFile("feature.txt", "feature\n");
        repo.Commit("Feature one");
        repo.WriteFile("feature.txt", "feature two\n");
        repo.Commit("Feature two");
        var featureSha = Head(repo);
        repo.Run("switch", "--quiet", "main");
        repo.WriteFile("main.txt", "main\n");
        repo.Commit("Main one");
        var mainSha = Head(repo);
        var ops = new BranchCompareOps(repo.Runner);

        Assert.Equal(mainSha, await ops.ResolveCommitAsync(repo.RepoPath, "main", TestContext.Current.CancellationToken));
        Assert.Equal(featureSha, await ops.ResolveCommitAsync(repo.RepoPath, "feature", TestContext.Current.CancellationToken));
        Assert.Equal(baseSha, await ops.ReadMergeBaseAsync(repo.RepoPath, mainSha, featureSha, TestContext.Current.CancellationToken));

        var commits = await ReadCommitsAsync(ops, repo.RepoPath, mainSha, featureSha);

        Assert.Equal(3, commits.Count);
        Assert.Contains(commits, commit => commit is
        {
            Side: BranchCompareSide.Current,
            IsEquivalent: false,
            Commit.Subject: "Main one",
        });
        Assert.Contains(commits, commit => commit is
        {
            Side: BranchCompareSide.Selected,
            IsEquivalent: false,
            Commit.Subject: "Feature one",
        });
        Assert.Contains(commits, commit => commit is
        {
            Side: BranchCompareSide.Selected,
            IsEquivalent: false,
            Commit.Subject: "Feature two",
        });

        var changes = await ops.ReadFileChangesAsync(repo.RepoPath, baseSha, featureSha, TestContext.Current.CancellationToken);
        var added = Assert.Single(changes);
        Assert.Equal("feature.txt", added.Path);
        Assert.Equal(FileChangeStatus.Added, added.Status);

        using var budget = new PatchReadBudget();
        var bounded = await ops.ReadFileDiffAsync(repo.RepoPath, baseSha, featureSha, "feature.txt", null, DiffWhitespace.Exact, budget, TestContext.Current.CancellationToken);
        Assert.Equal(BoundedDiffStatus.Complete, bounded.Status);
        var file = Assert.Single(bounded.Files);
        var lines = file.Hunks.SelectMany(hunk => hunk.Lines).ToList();
        Assert.Contains(lines, line => line.Kind == DiffLineKind.Added && line.Text == "feature two");
    }

    [Fact]
    public async Task CherryPickedChange_MarksBothCommitsEquivalentAndKeepsTheirSides()
    {
        using var repo = new TempRepo();
        repo.WriteFile("base.txt", "base\n");
        repo.Commit("Base");
        var baseSha = Head(repo);
        repo.Run("switch", "--quiet", "-c", "feature");
        repo.WriteFile("shared.txt", "shared\n");
        repo.Commit("Shared change");
        var featureSharedSha = Head(repo);
        repo.WriteFile("feature-only.txt", "feature\n");
        repo.Commit("Feature only");
        var featureSha = Head(repo);
        repo.Run("switch", "--quiet", "main");
        repo.WriteFile("main-only.txt", "main\n");
        repo.Commit("Main only");
        repo.Run("cherry-pick", "--quiet", featureSharedSha);
        var mainCherryPickSha = Head(repo);
        var mainSha = mainCherryPickSha;
        var ops = new BranchCompareOps(repo.Runner);

        var commits = await ReadCommitsAsync(ops, repo.RepoPath, mainSha, featureSha);

        Assert.Equal(4, commits.Count);
        Assert.Contains(commits, commit => commit is
        {
            Side: BranchCompareSide.Current,
            IsEquivalent: false,
            Commit.Subject: "Main only",
        });
        Assert.Contains(commits, commit => commit is
        {
            Side: BranchCompareSide.Selected,
            IsEquivalent: false,
            Commit.Subject: "Feature only",
        });
        var equivalents = commits.Where(commit => commit.IsEquivalent).ToList();
        Assert.Equal(2, equivalents.Count);
        Assert.Contains(equivalents, commit => commit.Side == BranchCompareSide.Current && commit.Commit.Sha == mainCherryPickSha);
        Assert.Contains(equivalents, commit => commit.Side == BranchCompareSide.Selected && commit.Commit.Sha == featureSharedSha);
        Assert.Equal(baseSha, await ops.ReadMergeBaseAsync(repo.RepoPath, mainSha, featureSha, TestContext.Current.CancellationToken));

        var changes = await ops.ReadFileChangesAsync(repo.RepoPath, baseSha, featureSha, TestContext.Current.CancellationToken);
        Assert.Contains(changes, change => change.Path == "shared.txt" && change.Status == FileChangeStatus.Added);
        Assert.Contains(changes, change => change.Path == "feature-only.txt" && change.Status == FileChangeStatus.Added);
        Assert.DoesNotContain(changes, change => change.Path == "main-only.txt");
    }

    [Fact]
    public async Task EquivalentCommits_ResolveSidesWithoutPerCommitAncestryCommands()
    {
        using var repo = new TempRepo();
        repo.WriteFile("base.txt", "base\n");
        repo.Commit("Base");
        repo.Run("switch", "--quiet", "-c", "feature");
        repo.WriteFile("shared.txt", "shared\n");
        repo.Commit("Shared change");
        var featureSharedSha = Head(repo);
        repo.WriteFile("feature-only.txt", "feature\n");
        repo.Commit("Feature only");
        var featureSha = Head(repo);
        repo.Run("switch", "--quiet", "main");
        repo.WriteFile("main-only.txt", "main\n");
        repo.Commit("Main only");
        repo.Run("cherry-pick", "--quiet", featureSharedSha);
        var mainCherryPickSha = Head(repo);
        var log = new MemoryCommandLog();
        var ops = new BranchCompareOps(new GitRunner(repo.Runner.ExecutablePath, log));

        var commits = await ReadCommitsAsync(ops, repo.RepoPath, mainCherryPickSha, featureSha);

        Assert.Equal(2, commits.Count(commit => commit.IsEquivalent));
        Assert.Equal(2, log.Entries.Count);
        Assert.Contains(log.Entries, entry => entry.Arguments.Contains("--cherry-mark"));
        Assert.Contains(log.Entries, entry =>
            entry.Arguments.Contains("--left-right") && !entry.Arguments.Contains("--cherry-mark"));
        Assert.DoesNotContain(log.Entries, entry => entry.Arguments.Contains("merge-base"));
    }

    [Fact]
    public async Task SameCommit_HasNoCommitsAndNoChanges()
    {
        using var repo = new TempRepo();
        repo.WriteFile("base.txt", "base\n");
        repo.Commit("Base");
        var sha = Head(repo);
        var ops = new BranchCompareOps(repo.Runner);

        Assert.Equal(sha, await ops.ReadMergeBaseAsync(repo.RepoPath, sha, sha, TestContext.Current.CancellationToken));
        Assert.Empty(await ReadCommitsAsync(ops, repo.RepoPath, sha, sha));
        Assert.Empty(await ops.ReadFileChangesAsync(repo.RepoPath, sha, sha, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RenameBinaryAndNonAsciiPaths_ArePreserved()
    {
        using var repo = new TempRepo();
        repo.WriteFile("old name.txt", "text\n");
        repo.WriteFile("файл с пробелом.txt", "one\n");
        File.WriteAllBytes(Path.Combine(repo.RepoPath, "image.bin"), [0, 1, 2, 255]);
        repo.Commit("Base");
        var baseSha = Head(repo);
        repo.Run("switch", "--quiet", "-c", "feature");
        repo.Run("mv", "old name.txt", "новое имя.txt");
        repo.WriteFile("файл с пробелом.txt", "two\n");
        File.WriteAllBytes(Path.Combine(repo.RepoPath, "image.bin"), [0, 3, 4, 255]);
        repo.Commit("Changes");
        var featureSha = Head(repo);
        var ops = new BranchCompareOps(repo.Runner);

        var changes = await ops.ReadFileChangesAsync(repo.RepoPath, baseSha, featureSha, TestContext.Current.CancellationToken);

        var renamed = Assert.Single(changes, change => change.Status == FileChangeStatus.Renamed);
        Assert.Equal("новое имя.txt", renamed.Path);
        Assert.Equal("old name.txt", renamed.OldPath);
        Assert.Contains(changes, change => change.Path == "файл с пробелом.txt" && change.Status == FileChangeStatus.Modified);
        Assert.Contains(changes, change => change.Path == "image.bin" && change.Status == FileChangeStatus.Modified);

        using var budget = new PatchReadBudget();
        var binary = await ops.ReadFileDiffAsync(repo.RepoPath, baseSha, featureSha, "image.bin", null, DiffWhitespace.Exact, budget, TestContext.Current.CancellationToken);
        Assert.Equal(BoundedDiffStatus.Complete, binary.Status);
        Assert.True(Assert.Single(binary.Files).IsBinary);

        using var renameBudget = new PatchReadBudget();
        var renamedDiff = await ops.ReadFileDiffAsync(repo.RepoPath, baseSha, featureSha, "новое имя.txt", "old name.txt", DiffWhitespace.Exact, renameBudget, TestContext.Current.CancellationToken);
        var file = Assert.Single(renamedDiff.Files);
        Assert.True(file.IsRenamed);
        Assert.Equal("old name.txt", file.OldPath);
        Assert.Equal("новое имя.txt", file.NewPath);
    }

    [Fact]
    public async Task RenameWithEdits_UsesPathBasedBinaryDiffAttributes()
    {
        using var repo = new TempRepo();
        const string oldPath = "old name.dat";
        const string newPath = "-новое имя.dat";
        var common = string.Concat(Enumerable.Range(1, 25).Select(n => $"common line {n}\n"));
        repo.WriteFile(".gitattributes", "*.dat -diff\n");
        repo.WriteFile(oldPath, common + "before\n");
        repo.Commit("Base");
        var fromSha = Head(repo);
        repo.Run("mv", "--", oldPath, newPath);
        repo.WriteFile(newPath, common + "after\n");
        repo.Commit("Rename and edit binary file");
        var toSha = Head(repo);
        var ops = new BranchCompareOps(repo.Runner);

        var treeDiff = repo.Run("diff", "-M", fromSha, toSha, "--").StandardOutput;
        Assert.Contains("Binary files ", treeDiff, StringComparison.Ordinal);
        var rename = Assert.Single(await ops.ReadFileChangesAsync(repo.RepoPath, fromSha, toSha, TestContext.Current.CancellationToken));
        Assert.Equal(FileChangeStatus.Renamed, rename.Status);
        using var budget = new PatchReadBudget();
        var result = await ops.ReadFileDiffAsync(repo.RepoPath, fromSha, toSha, rename, DiffWhitespace.Exact, budget, TestContext.Current.CancellationToken);

        Assert.Equal(BoundedDiffStatus.Complete, result.Status);
        var file = Assert.Single(result.Files);
        Assert.True(file.IsBinary);
        Assert.True(file.IsRenamed);
        Assert.Empty(file.Hunks);
        Assert.Equal((oldPath, newPath), (file.OldPath, file.NewPath));
        Assert.Equal((rename.OldOid, rename.NewOid), (file.OldBlobId, file.NewBlobId));
    }

    [Fact]
    public async Task PinnedSha_KeepsTheOldComparisonAfterTheBranchMoves()
    {
        using var repo = new TempRepo();
        repo.WriteFile("base.txt", "base\n");
        repo.Commit("Base");
        repo.Run("switch", "--quiet", "-c", "feature");
        repo.WriteFile("first.txt", "one\n");
        repo.Commit("Feature first");
        var pinnedFeature = Head(repo);
        repo.Run("switch", "--quiet", "main");
        repo.WriteFile("main.txt", "main\n");
        repo.Commit("Main");
        var mainSha = Head(repo);
        var ops = new BranchCompareOps(repo.Runner);
        var pinnedFromRef = await ops.ResolveCommitAsync(repo.RepoPath, "feature", TestContext.Current.CancellationToken);
        Assert.Equal(pinnedFeature, pinnedFromRef);

        repo.Run("switch", "--quiet", "feature");
        repo.WriteFile("second.txt", "two\n");
        repo.Commit("Feature second");
        Assert.NotEqual(pinnedFromRef, await ops.ResolveCommitAsync(repo.RepoPath, "feature", TestContext.Current.CancellationToken));
        var mergeBase = await ops.ReadMergeBaseAsync(repo.RepoPath, mainSha, pinnedFromRef, TestContext.Current.CancellationToken);

        var commits = await ReadCommitsAsync(ops, repo.RepoPath, mainSha, pinnedFromRef);
        var changes = await ops.ReadFileChangesAsync(repo.RepoPath, mergeBase!, pinnedFromRef, TestContext.Current.CancellationToken);

        Assert.Contains(commits, commit => commit.Commit.Subject == "Feature first" && commit.Side == BranchCompareSide.Selected);
        Assert.DoesNotContain(commits, commit => commit.Commit.Subject == "Feature second");
        Assert.Equal("first.txt", Assert.Single(changes).Path);
    }

    [Fact]
    public async Task MissingBranch_ThrowsGitException()
    {
        using var repo = new TempRepo();
        repo.WriteFile("base.txt", "base\n");
        repo.Commit("Base");
        var ops = new BranchCompareOps(repo.Runner);

        await Assert.ThrowsAsync<GitException>(() => ops.ResolveCommitAsync(repo.RepoPath, "missing-branch", TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("refs/heads/feature")]
    [InlineData("refs/remotes/origin/feature")]
    public async Task FullBranchRef_NeverFallsBackToAConflictingTag(string reference)
    {
        using var repo = new TempRepo();
        repo.Run("commit", "--quiet", "--allow-empty", "-m", "Tag target");
        var parent = Head(repo);
        repo.Run("tag", reference);
        repo.Run("commit", "--quiet", "--allow-empty", "-m", "Branch target");
        var head = Head(repo);
        repo.Run("update-ref", reference, head);
        var ops = new BranchCompareOps(repo.Runner);

        Assert.Equal(head, await ops.ResolveBranchCommitAsync(repo.RepoPath, reference, TestContext.Current.CancellationToken));
        Assert.Equal(head, await ops.ResolveCommitAsync(repo.RepoPath, "HEAD", TestContext.Current.CancellationToken));
        Assert.Equal(parent, await ops.ResolveCommitAsync(repo.RepoPath, reference + "~1", TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => ops.ResolveBranchCommitAsync(repo.RepoPath, reference + "~1", TestContext.Current.CancellationToken));

        repo.Run("update-ref", "-d", reference);

        await Assert.ThrowsAsync<InvalidOperationException>(() => ops.ResolveBranchCommitAsync(repo.RepoPath, reference, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task UnrelatedHistories_HaveNoMergeBaseButListBothSides()
    {
        using var repo = new TempRepo();
        repo.WriteFile("main.txt", "main\n");
        repo.Commit("Main root");
        var mainSha = Head(repo);
        repo.Run("checkout", "--quiet", "--orphan", "other");
        repo.Run("rm", "-rf", "--cached", ".");
        File.Delete(Path.Combine(repo.RepoPath, "main.txt"));
        repo.WriteFile("other.txt", "other\n");
        repo.Commit("Orphan root");
        var otherSha = Head(repo);
        var ops = new BranchCompareOps(repo.Runner);

        var mergeBase = await ops.ReadMergeBaseAsync(repo.RepoPath, mainSha, otherSha, TestContext.Current.CancellationToken);
        var commits = await ReadCommitsAsync(ops, repo.RepoPath, mainSha, otherSha);

        Assert.Null(mergeBase);
        Assert.Equal(2, commits.Count);
        Assert.Contains(commits, commit => commit.Commit.Subject == "Main root" && commit.Side == BranchCompareSide.Current);
        Assert.Contains(commits, commit => commit.Commit.Subject == "Orphan root" && commit.Side == BranchCompareSide.Selected);
    }

    private static string Head(TempRepo repo) => repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

    private static async Task<List<BranchCompareCommit>> ReadCommitsAsync(
        BranchCompareOps ops,
        string repoPath,
        string currentSha,
        string selectedSha)
    {
        var commits = new List<BranchCompareCommit>();
        await foreach (var commit in ops.ReadCommitsAsync(repoPath, currentSha, selectedSha))
        {
            commits.Add(commit);
        }

        return commits;
    }
}
