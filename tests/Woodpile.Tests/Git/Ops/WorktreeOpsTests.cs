using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class WorktreeOpsTests
{
    [Fact]
    public async Task ListAsync_ReturnsMainAndLinkedWorktrees()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");

        var linkPath = Path.Combine(repo.RepoPath, ".worktrees", "feature-one");
        Directory.CreateDirectory(Path.GetDirectoryName(linkPath)!);
        repo.Run("worktree", "add", "--quiet", "-b", "feature/one", linkPath, "HEAD");
        var operations = new WorktreeOps(repo.Runner);

        var worktrees = await operations.ListAsync(repo.RepoPath);

        Assert.Equal(2, worktrees.Count);
        Assert.True(worktrees[0].IsMain);
        Assert.Equal(Path.GetFullPath(repo.RepoPath), Path.GetFullPath(worktrees[0].Path));
        Assert.Equal("main", worktrees[0].Branch);
        Assert.False(worktrees[1].IsMain);
        Assert.Equal(Path.GetFullPath(linkPath), Path.GetFullPath(worktrees[1].Path));
        Assert.Equal("feature/one", worktrees[1].Branch);

        var status = await operations.ReadStatusAsync(linkPath);
        Assert.Equal("feature/one", status.Branch);
        Assert.Empty(status.Changes);
    }

    [Fact]
    public async Task EnsureExcludeAndAdd_CreatesWorktreeAndBranch()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var operations = new WorktreeOps(repo.Runner);

        var path = WorktreeOps.BuildWorktreePath(repo.RepoPath, "feature/demo");
        Assert.Equal(Path.Combine(repo.RepoPath, ".worktrees", "feature-demo"), path);
        Assert.Equal(
            Path.Combine(repo.RepoPath, "custom", "feature-demo"),
            WorktreeOps.BuildWorktreePath(repo.RepoPath, "feature/demo", "custom/{branch}"));
        var repoName = Path.GetFileName(repo.RepoPath);
        Assert.Equal(
            Path.GetFullPath(Path.Combine(repo.RepoPath, "..", $"{repoName}-wt", "feature-demo")),
            WorktreeOps.BuildWorktreePath(repo.RepoPath + Path.DirectorySeparatorChar, "feature/demo", "../{repo}-wt/{branch}"));

        Assert.True(await operations.EnsureExcludeAsync(session.CommonDir));
        Assert.False(await operations.EnsureExcludeAsync(session.CommonDir));
        var excludePath = Path.Combine(session.CommonDir, "info", "exclude");
        Assert.Contains("/.worktrees/", File.ReadAllLines(excludePath));

        await operations.AddAsync(repo.RepoPath, "feature/demo", path, "HEAD", existingBranch: false);

        var worktrees = await operations.ListAsync(repo.RepoPath);
        Assert.Equal(2, worktrees.Count);
        var linked = Assert.Single(worktrees, worktree => !worktree.IsMain);
        Assert.Equal(Path.GetFullPath(path), Path.GetFullPath(linked.Path));
        Assert.Equal("feature/demo", linked.Branch);
        Assert.True(Directory.Exists(path));

        var branchSha = repo.Run("rev-parse", "--verify", "refs/heads/feature/demo").StandardOutput.Trim();
        Assert.Equal(40, branchSha.Length);
    }

    [Fact]
    public async Task AddAsync_ExistingBranch_ChecksOutBranchInWorktree()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        repo.Branch("existing");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var operations = new WorktreeOps(repo.Runner);
        var path = WorktreeOps.BuildWorktreePath(repo.RepoPath, "existing");
        await operations.EnsureExcludeAsync(session.CommonDir);

        await operations.AddAsync(repo.RepoPath, "existing", path, basePoint: null, existingBranch: true);

        var status = await operations.ReadStatusAsync(path);
        Assert.Equal("existing", status.Branch);
        var mainStatus = await operations.ReadStatusAsync(repo.RepoPath);
        Assert.Equal("main", mainStatus.Branch);
    }

    [Fact]
    public async Task Metadata_RoundTripsAndDuplicatesTaskToBranchDescription()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var operations = new WorktreeOps(repo.Runner);
        var path = WorktreeOps.BuildWorktreePath(repo.RepoPath, "feature/meta");
        await operations.EnsureExcludeAsync(session.CommonDir);
        await operations.AddAsync(repo.RepoPath, "feature/meta", path, "HEAD", existingBranch: false);

        await operations.WriteMetadataAsync(path, new WorktreeMetadata
        {
            Agent = "claude",
            Task = "Add feature",
            Note = "WIP",
            CreatedAt = "2026-12-18T10:00:00.0000000+00:00",
        });
        await operations.SetBranchDescriptionAsync(path, "feature/meta", "Add feature");

        var loaded = await operations.ReadMetadataAsync(path);
        Assert.Equal("claude", loaded.Agent);
        Assert.Equal("Add feature", loaded.Task);
        Assert.Equal("WIP", loaded.Note);
        Assert.Equal("2026-12-18T10:00:00.0000000+00:00", loaded.CreatedAt);
        var json = await File.ReadAllTextAsync(await operations.GetMetadataPathAsync(path));
        Assert.Contains("\"agent\": \"claude\"", json);
        Assert.Contains("\"task\": \"Add feature\"", json);
        Assert.Contains("\"statusAt\": \"\"", json);

        var updated = await operations.UpdateStatusAsync(path, "running tests");
        Assert.Equal("running tests", updated.Status);
        Assert.False(string.IsNullOrEmpty(updated.StatusAt));
        var reloaded = await operations.ReadMetadataAsync(path);
        Assert.Equal("claude", reloaded.Agent);
        Assert.Equal("running tests", reloaded.Status);

        var description = repo.Run("-C", path, "config", "branch.feature/meta.description").StandardOutput.Trim();
        Assert.Equal("Add feature", description);
    }

    [Fact]
    public async Task GetInitialActivityAsync_UsesNewestChangedFileOrLastCommit()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("First commit");
        var operations = new WorktreeOps(repo.Runner);

        var cleanStatus = await operations.ReadStatusAsync(repo.RepoPath);
        var commitTime = await operations.GetInitialActivityAsync(repo.RepoPath, cleanStatus.Changes);
        Assert.NotNull(commitTime);
        Assert.True(Math.Abs((DateTimeOffset.UtcNow - commitTime!.Value).TotalMinutes) < 5);

        var timestamp = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        repo.WriteFile("file.txt", "two");
        File.SetLastWriteTimeUtc(Path.Combine(repo.RepoPath, "file.txt"), timestamp);
        var dirtyStatus = await operations.ReadStatusAsync(repo.RepoPath);
        var fileTime = await operations.GetInitialActivityAsync(repo.RepoPath, dirtyStatus.Changes);
        Assert.Equal(new DateTimeOffset(timestamp, TimeSpan.Zero), fileTime);
    }

    [Fact]
    public async Task GetInitialActivityAsync_RespectsCancellation()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("First commit");
        var operations = new WorktreeOps(repo.Runner);
        repo.WriteFile("file.txt", "two");
        var status = await operations.ReadStatusAsync(repo.RepoPath);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => operations.GetInitialActivityAsync(repo.RepoPath, status.Changes, cancellation.Token));
    }

    [Theory]
    [InlineData(3, 2)]
    [InlineData(4, 3)]
    public async Task GetInitialActivityAsync_StopsAfterMaxFiles(int maxFiles, int expectedDay)
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("First commit");
        var operations = new WorktreeOps(repo.Runner, maxFiles);
        var oldTime = new DateTime(2026, 2, 2, 4, 5, 6, DateTimeKind.Utc);
        var newTime = new DateTime(2026, 2, 3, 4, 5, 6, DateTimeKind.Utc);
        // Status lists "folder/" before "newer.txt", so the folder uses up the limit first.
        var folder = Path.Combine(repo.RepoPath, "folder");
        Directory.CreateDirectory(folder);
        for (var index = 0; index < 3; index++)
        {
            var path = Path.Combine(folder, $"file-{index}.txt");
            File.WriteAllText(path, "x");
            File.SetLastWriteTimeUtc(path, oldTime);
        }

        var newer = Path.Combine(repo.RepoPath, "newer.txt");
        File.WriteAllText(newer, "x");
        File.SetLastWriteTimeUtc(newer, newTime);

        var status = await operations.ReadStatusAsync(repo.RepoPath);
        var activity = await operations.GetInitialActivityAsync(repo.RepoPath, status.Changes);

        Assert.Equal(new DateTimeOffset(2026, 2, expectedDay, 4, 5, 6, TimeSpan.Zero), activity);
    }

    [Fact]
    public async Task RemoveAsync_RequiresForceForDirtyWorktree()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var operations = new WorktreeOps(repo.Runner);
        var path = WorktreeOps.BuildWorktreePath(repo.RepoPath, "remove-me");
        await operations.EnsureExcludeAsync(session.CommonDir);
        await operations.AddAsync(repo.RepoPath, "remove-me", path, "HEAD", existingBranch: false);
        await File.WriteAllTextAsync(Path.Combine(path, "dirty.txt"), "dirty");

        await Assert.ThrowsAsync<GitException>(() => operations.RemoveAsync(repo.RepoPath, path, force: false));
        await operations.RemoveAsync(repo.RepoPath, path, force: true);

        Assert.False(Directory.Exists(path));
        var worktrees = await operations.ListAsync(repo.RepoPath);
        Assert.Single(worktrees);
        Assert.True(worktrees[0].IsMain);
    }

    [Fact]
    public async Task LockUnlockAndPrune_UpdateWorktreeList()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var operations = new WorktreeOps(repo.Runner);
        var path = WorktreeOps.BuildWorktreePath(repo.RepoPath, "locked");
        await operations.EnsureExcludeAsync(session.CommonDir);
        await operations.AddAsync(repo.RepoPath, "locked", path, "HEAD", existingBranch: false);

        await operations.LockAsync(repo.RepoPath, path);
        var locked = (await operations.ListAsync(repo.RepoPath)).Single(worktree => !worktree.IsMain);
        Assert.True(locked.IsLocked);
        await operations.UnlockAsync(repo.RepoPath, path);
        var unlocked = (await operations.ListAsync(repo.RepoPath)).Single(worktree => !worktree.IsMain);
        Assert.False(unlocked.IsLocked);

        Directory.Delete(path, recursive: true);
        await operations.PruneAsync(repo.RepoPath);
        var remaining = await operations.ListAsync(repo.RepoPath);
        Assert.Single(remaining);
        Assert.True(remaining[0].IsMain);
    }

    [Fact]
    public async Task IsBranchMergedAndReadBranchDiff_WorkAgainstBase()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        repo.Branch("merged");
        repo.Run("switch", "--quiet", "-c", "feature");
        repo.WriteFile("feature.txt", "feature");
        repo.Commit("Feature commit");
        repo.Checkout("main");
        var operations = new WorktreeOps(repo.Runner);

        Assert.True(await operations.IsBranchMergedAsync(repo.RepoPath, "merged", "main"));
        Assert.False(await operations.IsBranchMergedAsync(repo.RepoPath, "feature", "main"));

        var diff = await operations.ReadBranchDiffAsync(repo.RepoPath, "main", "feature");
        var file = Assert.Single(diff);
        Assert.Equal("feature.txt", file.NewPath);
    }
}
