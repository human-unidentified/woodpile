using Woodpile.Core.Model;
using Woodpile.Core.Ops;
using Woodpile.Core.Tests.Fixtures;

namespace Woodpile.Core.Tests.Ops;

public sealed class RepoSessionTests
{
    [Fact]
    public async Task OpenAsync_ExposesRepositoryReadOperations()
    {
        using var repo = new TempRepo();
        repo.WriteFile("tracked.txt", "one\n");
        repo.Commit("Base commit");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);

        Assert.Equal(Path.GetFullPath(repo.RepoPath), session.RepoPath);
        Assert.True(Directory.Exists(session.GitDir));
        Assert.True(Directory.Exists(session.CommonDir));

        var refs = await session.ReadRefsAsync();
        Assert.Contains(refs, r => r.Kind == RefKind.LocalBranch && r.Name == "main" && r.IsCurrent);

        var headInfo = await session.ReadHeadAsync();
        Assert.False(headInfo.IsDetached);
        Assert.Equal("main", headInfo.Branch);
        Assert.Equal(head, headInfo.Sha);

        var status = await session.ReadStatusAsync();
        Assert.Equal("main", status.Branch);
        Assert.Equal(RepoState.Clean, status.State);
        Assert.Empty(status.Changes);

        var history = new List<Commit>();
        await foreach (var commit in session.ReadHistoryAsync(HistoryScope.AllBranches))
        {
            history.Add(commit);
        }

        var commitFromLog = Assert.Single(history);
        Assert.Equal("Base commit", commitFromLog.Subject);
        Assert.Equal("Base commit", await session.ReadBodyAsync(head));

        var commitDiff = await session.ReadCommitDiffAsync(head);
        var diffFile = Assert.Single(commitDiff);
        Assert.Equal("tracked.txt", diffFile.NewPath);
        Assert.True(diffFile.IsNewFile);

        var commitChanges = await session.ReadCommitFileChangesAsync(head);
        Assert.Equal("tracked.txt", Assert.Single(commitChanges).Path);

        repo.WriteFile("tracked.txt", "two\n");
        var workingDiff = await session.ReadWorkingDiffAsync();
        Assert.Equal("tracked.txt", Assert.Single(workingDiff).NewPath);

        var worktrees = await session.ReadWorktreesAsync();
        Assert.True(Assert.Single(worktrees).IsMain);

        var submodules = await session.ReadSubmodulesAsync();
        Assert.Empty(submodules);

        RepoChangeKind? changedKind = null;
        session.Changed += (_, kind) => changedKind = kind;
        session.NotifyChanged(RepoChangeKind.Status);
        Assert.Equal(RepoChangeKind.Status, changedKind);
    }

    [Fact]
    public async Task OpenAsync_FromSubdirectory_ResolvesTopLevelPath()
    {
        using var repo = new TempRepo();
        repo.WriteFile("nested/dir/file.txt", "content");
        repo.Commit("Nested file");
        var nestedPath = Path.Combine(repo.RepoPath, "nested", "dir");

        var session = await RepoSession.OpenAsync(repo.Runner, nestedPath);

        Assert.Equal(Path.GetFullPath(repo.RepoPath), session.RepoPath);
    }

    [Fact]
    public async Task OpenAsync_WhenPathDoesNotExist_ThrowsDirectoryNotFound()
    {
        using var repo = new TempRepo();
        var missing = Path.Combine(repo.RepoPath, "does-not-exist");

        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => RepoSession.OpenAsync(repo.Runner, missing));
    }
}
