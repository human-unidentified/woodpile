using System.Text;
using Woodpile.Core.Git;
using Woodpile.Core.Ops;
using Woodpile.Core.Tests.Fixtures;

namespace Woodpile.Core.Tests.Ops;

public sealed class MergeOpsTests
{
    [Fact]
    public async Task RenameAndDeleteBranch_WorkOnTempRepo()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        repo.Branch("old-name");
        var branches = new BranchOps(repo.Runner);

        await branches.RenameAsync(repo.RepoPath, "old-name", "new-name");
        var renamed = repo.Run("branch", "--list", "new-name").StandardOutput;
        Assert.Contains("new-name", renamed);

        await branches.DeleteAsync(repo.RepoPath, "new-name");
        var deleted = repo.Run("branch", "--list", "new-name").StandardOutput;
        Assert.DoesNotContain("new-name", deleted);
    }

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

        var result = await new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "feature", noFastForward: true);

        Assert.Equal(0, result.ExitCode);
        var parents = repo.Run("show", "-s", "--format=%P", "HEAD").StandardOutput.Trim();
        Assert.Equal(2, parents.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);
        var status = await new Woodpile.Core.Parsing.StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath);
        Assert.Equal(Woodpile.Core.Model.RepoState.Clean, status.State);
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
        var result = await operations.MergeAsync(repo.RepoPath, "feature");
        Assert.Equal(1, result.ExitCode);
        var status = await new Woodpile.Core.Parsing.StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath);
        Assert.Equal(Woodpile.Core.Model.RepoState.Merging, status.State);
        Assert.Contains(status.Changes, c => c.Path == "file.txt" && c.Status == Woodpile.Core.Model.FileChangeStatus.Unmerged);

        await operations.TakeOursAsync(repo.RepoPath, "file.txt");
        Assert.Equal("main", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
        await operations.ContinueAsync(repo.RepoPath, Woodpile.Core.Model.RepoState.Merging);
        var after = await new Woodpile.Core.Parsing.StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath);
        Assert.Equal(Woodpile.Core.Model.RepoState.Clean, after.State);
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
        var result = await operations.MergeAsync(repo.RepoPath, "feature");
        Assert.Equal(1, result.ExitCode);
        await operations.AbortAsync(repo.RepoPath, Woodpile.Core.Model.RepoState.Merging);
        var status = await new Woodpile.Core.Parsing.StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath);
        Assert.Equal(Woodpile.Core.Model.RepoState.Clean, status.State);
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
        await new MergeOps(repo.Runner).MergeAsync(repo.RepoPath, "feature");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new MergeOps(repo.Runner).MarkResolvedAsync(repo.RepoPath, "file.txt"));
        Assert.Contains("conflict markers", error.Message);
    }

    [Fact]
    public async Task MarkResolved_WithMarkerInMiddleOfLine_MarksResolved()
    {
        using var repo = new TempRepo();
        repo.WriteFile("docs.md", "A conflict marker looks like <<<<<<< HEAD in documentation.\n");

        await new MergeOps(repo.Runner).MarkResolvedAsync(repo.RepoPath, "docs.md");

        Assert.Contains("docs.md", repo.Run("diff", "--cached", "--name-only").StandardOutput);
    }

    [Fact]
    public async Task MarkResolved_WithLineStartMarkerPair_Throws()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "<<<<<<< HEAD\nours\n=======\ntheirs\n>>>>>>> feature\n");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new MergeOps(repo.Runner).MarkResolvedAsync(repo.RepoPath, "file.txt"));
        Assert.Contains("conflict markers", error.Message);
    }

    [Fact]
    public async Task HasConflictMarkers_ChecksLineStartPairInTextFile()
    {
        using var repo = new TempRepo();
        repo.WriteFile("pair.txt", "<<<<<<< HEAD\nours\n=======\ntheirs\n>>>>>>> feature\n");
        repo.WriteFile("inline.txt", "A marker looks like <<<<<<< HEAD in prose.\n");
        var operations = new MergeOps(repo.Runner);

        Assert.True(await operations.HasConflictMarkersAsync(repo.RepoPath, "pair.txt"));
        Assert.False(await operations.HasConflictMarkersAsync(repo.RepoPath, "inline.txt"));
    }

    [Fact]
    public async Task MarkResolved_WithIncompleteMarkerPair_MarksResolved()
    {
        using var repo = new TempRepo();
        repo.WriteFile("notes.txt", "<<<<<<< HEAD\nstill editing\n>>>>>>>feature\n<<<<<<<HEAD\n");

        await new MergeOps(repo.Runner).MarkResolvedAsync(repo.RepoPath, "notes.txt");

        Assert.Contains("notes.txt", repo.Run("diff", "--cached", "--name-only").StandardOutput);
    }

    [Fact]
    public async Task MarkResolved_WithBinaryFile_MarksResolved()
    {
        using var repo = new TempRepo();
        var content = Encoding.UTF8.GetBytes("<<<<<<< HEAD\ntext\n=======\n>>>>>>> feature\n");
        var bytes = new byte[content.Length + 1];
        bytes[0] = 0;
        content.CopyTo(bytes, 1);
        File.WriteAllBytes(Path.Combine(repo.RepoPath, "binary.bin"), bytes);

        await new MergeOps(repo.Runner).MarkResolvedAsync(repo.RepoPath, "binary.bin");

        Assert.Contains("binary.bin", repo.Run("diff", "--cached", "--name-only").StandardOutput);
    }

    [Fact]
    public async Task MarkResolved_WithLargeFile_MarksResolved()
    {
        using var repo = new TempRepo();
        var content = "<<<<<<< HEAD\ntext\n=======\n>>>>>>> feature\n" + new string('x', 5 * 1024 * 1024);
        repo.WriteFile("large.txt", content);

        await new MergeOps(repo.Runner).MarkResolvedAsync(repo.RepoPath, "large.txt");

        Assert.Contains("large.txt", repo.Run("diff", "--cached", "--name-only").StandardOutput);
    }

    [Fact]
    public async Task RebaseAsync_ReplaysCurrentBranchOntoTarget()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.Branch("feature");
        repo.WriteFile("main.txt", "main");
        repo.Commit("Main change");
        repo.Checkout("feature");
        repo.WriteFile("feature.txt", "feature");
        repo.Commit("Feature change");
        var mainSha = repo.Run("rev-parse", "main").StandardOutput.Trim();

        await new MergeOps(repo.Runner).RebaseAsync(repo.RepoPath, "main");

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
        await operations.RebaseAsync(repo.RepoPath, "main");
        var status = await new Woodpile.Core.Parsing.StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath);
        Assert.Equal(Woodpile.Core.Model.RepoState.Rebasing, status.State);
        Assert.Contains(status.Changes, change => change.Path == "file.txt" && change.Status == Woodpile.Core.Model.FileChangeStatus.Unmerged);

        await operations.AbortAsync(repo.RepoPath, Woodpile.Core.Model.RepoState.Rebasing);
        var after = await new Woodpile.Core.Parsing.StatusParser(repo.Runner).ReadStatusAsync(repo.RepoPath);
        Assert.Equal(Woodpile.Core.Model.RepoState.Clean, after.State);
        Assert.Equal(featureSha, repo.Run("rev-parse", "HEAD").StandardOutput.Trim());
    }
}
