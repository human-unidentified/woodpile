using Woodpile.Git.Ops;
using Woodpile.Platform.Shell;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class DiscardOpsTests
{
    [Fact]
    public async Task Discard_TrackedAndUntrackedFiles_RestoresTrackedAndDeletesUntracked()
    {
        using var repo = new TempRepo();
        repo.WriteFile("tracked.txt", "original");
        repo.Commit("initial");
        repo.WriteFile("tracked.txt", "changed");
        repo.WriteFile("new.txt", "untracked");
        repo.WriteFile("folder/inner.txt", "untracked");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);

        await new DiscardOps(session, new DeletingShell()).DiscardAsync(["tracked.txt"], ["new.txt", "folder/inner.txt"], ["folder/"]);

        Assert.Equal("original", File.ReadAllText(Path.Combine(repo.RepoPath, "tracked.txt")));
        Assert.False(File.Exists(Path.Combine(repo.RepoPath, "new.txt")));
        Assert.False(Directory.Exists(Path.Combine(repo.RepoPath, "folder")));
    }

    [Fact]
    public async Task Discard_OnlyUntrackedFiles_DeletesThem()
    {
        using var repo = new TempRepo();
        repo.WriteFile("tracked.txt", "original");
        repo.Commit("initial");
        repo.WriteFile("new.txt", "untracked");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);

        await new DiscardOps(session, new DeletingShell()).DiscardAsync([], ["new.txt"], []);

        Assert.False(File.Exists(Path.Combine(repo.RepoPath, "new.txt")));
    }

    [Fact]
    public async Task Discard_FileAddedToFolderAfterTheList_KeepsIt()
    {
        using var repo = new TempRepo();
        repo.WriteFile("folder/listed.txt", "untracked");
        repo.WriteFile("folder/later.txt", "untracked");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);

        await new DiscardOps(session, new DeletingShell()).DiscardAsync([], ["folder/listed.txt"], ["folder/"]);

        Assert.False(File.Exists(Path.Combine(repo.RepoPath, "folder", "listed.txt")));
        Assert.True(File.Exists(Path.Combine(repo.RepoPath, "folder", "later.txt")));
    }

    private sealed class DeletingShell : IPlatformShell
    {
        public void OpenFolder(string path) { }

        public void OpenFile(string path) { }

        public void OpenUrl(string url) { }

        public void OpenInEditor(string? command, string path) { }

        public void OpenTerminal(string path, string? command = null) { }

        public void DeleteToRecycleBin(string path) => File.Delete(path);

        public void AllowSetForegroundWindow(int processId) { }
    }
}
