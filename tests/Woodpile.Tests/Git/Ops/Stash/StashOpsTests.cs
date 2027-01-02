using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class StashOpsTests
{
    [Fact]
    public async Task CreateListDiffPop_WorksWithUntrackedFile()
    {
        using var repo = new TempRepo();
        repo.WriteFile("tracked.txt", "base");
        repo.Commit("Base");
        repo.WriteFile("tracked.txt", "changed");
        repo.WriteFile("new.txt", "untracked");
        var operations = new StashOps(repo.Runner);

        await operations.CreateAsync(repo.RepoPath, "My stash", includeUntracked: true, cancellationToken: TestContext.Current.CancellationToken);

        var stashes = await operations.ListAsync(repo.RepoPath, TestContext.Current.CancellationToken);
        var entry = Assert.Single(stashes);
        Assert.Equal("stash@{0}", entry.RefName);
        Assert.Contains("My stash", entry.Message);
        Assert.False(File.Exists(Path.Combine(repo.RepoPath, "new.txt")));
        Assert.Equal("base", File.ReadAllText(Path.Combine(repo.RepoPath, "tracked.txt")));

        var files = await operations.ReadDiffAsync(repo.RepoPath, entry.RefName, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains(files, file => file.NewPath == "tracked.txt");

        await operations.PopAsync(repo.RepoPath, entry.RefName, expectedSha: entry.Sha, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("changed", File.ReadAllText(Path.Combine(repo.RepoPath, "tracked.txt")));
        Assert.Equal("untracked", File.ReadAllText(Path.Combine(repo.RepoPath, "new.txt")));
        Assert.Empty(await operations.ListAsync(repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ReadDiff_IncludesUntrackedFiles()
    {
        using var repo = new TempRepo();
        repo.WriteFile("tracked.txt", "base");
        repo.Commit("Base");
        repo.WriteFile("new.txt", "untracked");
        var operations = new StashOps(repo.Runner);
        await operations.CreateAsync(repo.RepoPath, "With untracked", includeUntracked: true, cancellationToken: TestContext.Current.CancellationToken);

        var files = await operations.ReadDiffAsync(repo.RepoPath, "stash@{0}", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains(files, file => file.NewPath == "new.txt");
    }

    [Fact]
    public async Task Apply_KeepsStash_DropRemovesIt()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "changed");
        var operations = new StashOps(repo.Runner);
        await operations.CreateAsync(repo.RepoPath, "Keep me", cancellationToken: TestContext.Current.CancellationToken);
        var entry = Assert.Single(await operations.ListAsync(repo.RepoPath, TestContext.Current.CancellationToken));

        await operations.ApplyAsync(repo.RepoPath, entry.RefName, expectedSha: entry.Sha, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("changed", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
        Assert.Single(await operations.ListAsync(repo.RepoPath, TestContext.Current.CancellationToken));

        await operations.DropAsync(repo.RepoPath, entry.RefName, expectedSha: entry.Sha, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Empty(await operations.ListAsync(repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ApplyConflict_LeavesUnmergedChanges()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "stashed");
        var operations = new StashOps(repo.Runner);
        await operations.CreateAsync(repo.RepoPath, "Conflict stash", cancellationToken: TestContext.Current.CancellationToken);

        repo.WriteFile("file.txt", "committed");
        repo.Commit("Conflicting change");
        var entry = Assert.Single(await operations.ListAsync(repo.RepoPath, TestContext.Current.CancellationToken));

        await operations.ApplyAsync(repo.RepoPath, entry.RefName, expectedSha: entry.Sha, cancellationToken: TestContext.Current.CancellationToken);

        var status = await new StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains(status.Changes, change => change.Path == "file.txt" && change.Status == FileChangeStatus.Unmerged);
        Assert.Single(await operations.ListAsync(repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ReadDiff_BySha_ShowsFirstStashAfterSecondStashAndAfterDrop()
    {
        using var repo = new TempRepo();
        repo.WriteFile("tracked.txt", "base");
        repo.Commit("Base");
        var operations = new StashOps(repo.Runner);

        repo.WriteFile("tracked.txt", "first stash content");
        repo.WriteFile("first-new.txt", "first new file");
        await operations.CreateAsync(repo.RepoPath, "First", includeUntracked: true, cancellationToken: TestContext.Current.CancellationToken);
        var first = Assert.Single(await operations.ListAsync(repo.RepoPath, TestContext.Current.CancellationToken));

        repo.WriteFile("tracked.txt", "second stash content");
        repo.WriteFile("second-new.txt", "second new file");
        await operations.CreateAsync(repo.RepoPath, "Second", includeUntracked: true, cancellationToken: TestContext.Current.CancellationToken);

        var files = await operations.ReadDiffAsync(repo.RepoPath, first.Sha, cancellationToken: TestContext.Current.CancellationToken);
        AssertFirstStash(files);

        var currentFirst = Assert.Single(
            await operations.ListAsync(repo.RepoPath, TestContext.Current.CancellationToken),
            entry => entry.Sha == first.Sha);
        await operations.DropAsync(repo.RepoPath, currentFirst.RefName, expectedSha: first.Sha, cancellationToken: TestContext.Current.CancellationToken);

        var afterDrop = await operations.ReadDiffAsync(repo.RepoPath, first.Sha, cancellationToken: TestContext.Current.CancellationToken);
        AssertFirstStash(afterDrop);

        static void AssertFirstStash(IReadOnlyList<DiffFile> files)
        {
            Assert.Contains(files, file => file.NewPath == "tracked.txt"
                && file.Hunks.SelectMany(hunk => hunk.Lines).Any(line => line.Text == "first stash content"));
            Assert.Contains(files, file => file.NewPath == "first-new.txt");
            Assert.DoesNotContain(files, file => file.NewPath == "second-new.txt");
            Assert.DoesNotContain(
                files.SelectMany(file => file.Hunks.SelectMany(hunk => hunk.Lines)),
                line => line.Text == "second stash content");
        }
    }

    [Fact]
    public async Task StaleEntry_IsRejectedForApplyPopAndDrop()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        var operations = new StashOps(repo.Runner);

        repo.WriteFile("file.txt", "first");
        await operations.CreateAsync(repo.RepoPath, "First", cancellationToken: TestContext.Current.CancellationToken);
        var stale = Assert.Single(await operations.ListAsync(repo.RepoPath, TestContext.Current.CancellationToken));

        repo.WriteFile("file.txt", "second");
        await operations.CreateAsync(repo.RepoPath, "Second", cancellationToken: TestContext.Current.CancellationToken);

        var applyError = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.ApplyAsync(repo.RepoPath, stale.RefName, expectedSha: stale.Sha, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal("Stash list changed. Refresh and try again.", applyError.Message);

        var popError = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.PopAsync(repo.RepoPath, stale.RefName, expectedSha: stale.Sha, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal("Stash list changed. Refresh and try again.", popError.Message);

        var dropError = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.DropAsync(repo.RepoPath, stale.RefName, expectedSha: stale.Sha, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal("Stash list changed. Refresh and try again.", dropError.Message);

        Assert.Equal("base", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
        Assert.Equal(2, (await operations.ListAsync(repo.RepoPath, TestContext.Current.CancellationToken)).Count);
    }
}
