using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class MergeOpsTests
{
    [Fact]
    public async Task MergeAsync_NoFastForward_CreatesMergeCommit()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.Branch("feature");
        repo.Checkout("feature");
        repo.WriteFile("feature.txt", "feature");
        repo.Commit("Feature change");
        repo.Checkout("main");

        var result = await new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "feature", MergeMode.NoFastForward, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        var parents = repo.Run("show", "-s", "--format=%P", "HEAD").StandardOutput.Trim();
        Assert.Equal(2, parents.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);
        var status = await new Woodpile.Git.Parsing.StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(Woodpile.Git.Model.RepoState.Clean, status.State);
        Assert.Empty(status.Changes);
    }

    [Fact]
    public async Task MergeConflict_CanResolveAndContinue()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.Branch("feature");
        repo.Checkout("feature");
        repo.WriteFile("file.txt", "feature");
        repo.Commit("Feature change");
        repo.Checkout("main");
        repo.WriteFile("file.txt", "main");
        repo.Commit("Main change");

        var operations = new MergeOps(repo.Runner);
        var result = await operations.MergeAsync(repo.RepoPath, "feature", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(1, result.ExitCode);
        var status = await new Woodpile.Git.Parsing.StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(Woodpile.Git.Model.RepoState.Merging, status.State);
        Assert.Contains(status.Changes, c => c.Path == "file.txt" && c.Status == Woodpile.Git.Model.FileChangeStatus.Unmerged);

        await operations.TakeOursAsync(repo.RepoPath, "file.txt", TestContext.Current.CancellationToken);
        Assert.Equal("main", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
        await operations.ContinueAsync(repo.RepoPath, Woodpile.Git.Model.RepoState.Merging, cancellationToken: TestContext.Current.CancellationToken);
        var after = await new Woodpile.Git.Parsing.StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(Woodpile.Git.Model.RepoState.Clean, after.State);
        Assert.Empty(after.Changes);
    }

    [Fact]
    public async Task MergeConflict_AbortRestoresCleanState()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.Branch("feature");
        repo.Checkout("feature");
        repo.WriteFile("file.txt", "feature");
        repo.Commit("Feature change");
        repo.Checkout("main");
        repo.WriteFile("file.txt", "main");
        repo.Commit("Main change");

        var operations = new MergeOps(repo.Runner);
        var result = await operations.MergeAsync(repo.RepoPath, "feature", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(1, result.ExitCode);
        await operations.AbortAsync(repo.RepoPath, Woodpile.Git.Model.RepoState.Merging, cancellationToken: TestContext.Current.CancellationToken);
        var status = await new Woodpile.Git.Parsing.StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(Woodpile.Git.Model.RepoState.Clean, status.State);
        Assert.Empty(status.Changes);
    }

    [Fact]
    public async Task MarkResolved_WithConflictMarkers_Throws()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.Branch("feature");
        repo.Checkout("feature");
        repo.WriteFile("file.txt", "feature");
        repo.Commit("Feature change");
        repo.Checkout("main");
        repo.WriteFile("file.txt", "main");
        repo.Commit("Main change");
        await new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "feature", cancellationToken: TestContext.Current.CancellationToken);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new MergeOps(repo.Runner).MarkResolvedAsync(repo.RepoPath, "file.txt", cancellationToken: TestContext.Current.CancellationToken));
        Assert.Contains("conflict markers", error.Message);
    }

    [Fact]
    public async Task MarkResolved_WithMarkerInMiddleOfLine_MarksResolved()
    {
        using var repo = new TempRepo();
        repo.WriteFile("docs.md", "A conflict marker looks like <<<<<<< HEAD in documentation.\n");

        await new MergeOps(repo.Runner).MarkResolvedAsync(repo.RepoPath, "docs.md", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains("docs.md", repo.Run("diff", "--cached", "--name-only").StandardOutput);
    }

    [Fact]
    public async Task MarkResolved_AllowingConflictMarkers_StagesFileWithMarkers()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "<<<<<<< HEAD\nours\n=======\ntheirs\n>>>>>>> feature\n");

        await new MergeOps(repo.Runner).MarkResolvedAsync(repo.RepoPath, "file.txt", allowConflictMarkers: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains("file.txt", repo.Run("diff", "--cached", "--name-only").StandardOutput);
    }

    [Fact]
    public async Task RebaseAsync_ReplaysCurrentBranchOntoRemoteTrackingRefAndKeepsBackup()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.Branch("feature");
        repo.Branch("origin/main");
        repo.WriteFile("main.txt", "main");
        repo.Commit("Main change");
        repo.Checkout("feature");
        repo.WriteFile("feature.txt", "feature");
        repo.Commit("Feature change");
        var mainSha = repo.Run("rev-parse", "main").StandardOutput.Trim();

        const string remoteRef = "refs/remotes/origin/main";
        repo.Run("update-ref", remoteRef, mainSha);
        var originalHead = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

        await new MergeOps(repo.Runner).RebaseAsync(repo.RepoPath, remoteRef, cancellationToken: TestContext.Current.CancellationToken);

        var backupSha = repo.Run("for-each-ref", "--format=%(objectname)", "refs/woodpile/backup/").StandardOutput.Trim();
        Assert.Equal(originalHead, backupSha);

        Assert.Equal(mainSha, repo.Run("rev-parse", "feature~1").StandardOutput.Trim());
        Assert.Equal("Feature change", repo.Run("log", "-1", "--format=%s").StandardOutput.Trim());
    }

    [Fact]
    public async Task RebaseConflict_StopsInRebasingStateAndCanAbort()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.Branch("feature");
        repo.WriteFile("file.txt", "main");
        repo.Commit("Main change");
        repo.Checkout("feature");
        repo.WriteFile("file.txt", "feature");
        repo.Commit("Feature change");
        var featureSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

        var operations = new MergeOps(repo.Runner);
        await operations.RebaseAsync(repo.RepoPath, "main", cancellationToken: TestContext.Current.CancellationToken);
        var status = await new Woodpile.Git.Parsing.StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(Woodpile.Git.Model.RepoState.Rebasing, status.State);
        Assert.Contains(status.Changes, change => change.Path == "file.txt" && change.Status == Woodpile.Git.Model.FileChangeStatus.Unmerged);

        await operations.AbortAsync(repo.RepoPath, Woodpile.Git.Model.RepoState.Rebasing, cancellationToken: TestContext.Current.CancellationToken);
        var after = await new Woodpile.Git.Parsing.StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(Woodpile.Git.Model.RepoState.Clean, after.State);
        Assert.Equal(featureSha, repo.Run("rev-parse", "HEAD").StandardOutput.Trim());
    }
}
