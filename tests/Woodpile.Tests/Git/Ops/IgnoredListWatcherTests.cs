using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Fixtures.WatcherProbe;

namespace Woodpile.Tests.Git.Ops;

// A path that was ignored once must count again when it is another thing now.
[Trait("Category", "Integration")]
public sealed class IgnoredListWatcherTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IgnoredFolderReplacedByFile_RaisesEvent(bool worktreeWatcher)
    {
        using var repo = CreateRepo("build/\n");
        repo.WriteFile("build/x", "zero");
        using var probe = new WatcherProbe(repo, repo.RepoPath, worktreeWatcher);
        await probe.WriteIgnoredAsync("build/x");
        Directory.Delete(Path.Combine(repo.RepoPath, "build"), recursive: true);
        await probe.SettleAsync();

        await probe.WaitForEventAsync(attempt => Write(repo.RepoPath, "build", $"file {attempt}"));
    }

    // Git says that "logs/*" matches the deleted folder, but the "!" rule shows the file that was in it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeletedFolderWithAVisibleFile_RaisesEvent(bool worktreeWatcher)
    {
        using var repo = CreateRepo("logs/*\n!logs/keep.txt\n");
        using var probe = new WatcherProbe(repo, repo.RepoPath, worktreeWatcher);

        await probe.WaitForEventAsync(_ =>
        {
            Write(repo.RepoPath, "logs/keep.txt", "text");
            probe.SettleAsync().Wait();
            Directory.Delete(Path.Combine(repo.RepoPath, "logs"), recursive: true);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConstantWrites_DoNotHoldBackTheEvent(bool worktreeWatcher)
    {
        using var repo = CreateRepo("*.log\n");
        using var probe = new WatcherProbe(repo, repo.RepoPath, worktreeWatcher);
        for (var i = 0; i < 40; i++)
        {
            Write(repo.RepoPath, "src/a.txt", $"change {i}");
            await Task.Delay(100);
        }

        Assert.NotEqual(0, probe.Events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FolderWithIgnoreFileReplaced_RaisesEvent(bool worktreeWatcher)
    {
        using var repo = CreateRepo("*.log\n");
        repo.WriteFile("pkg/.gitignore", "out/\n");
        repo.WriteFile("pkg/out/x", "zero");
        using var probe = new WatcherProbe(repo, repo.RepoPath, worktreeWatcher);
        await probe.WriteIgnoredAsync("pkg/out/x");
        Directory.Move(Path.Combine(repo.RepoPath, "pkg"), Path.Combine(repo.RepoPath, "old"));
        Directory.CreateDirectory(Path.Combine(repo.RepoPath, "pkg", "out"));
        await probe.SettleAsync();

        await probe.WaitForEventAsync(attempt => Write(repo.RepoPath, "pkg/out/x", $"change {attempt}"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TrackedFileWithOtherCaseInTheIndex_RaisesEvent(bool worktreeWatcher)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var repo = CreateRepo("bin/\nсборка/\n");
        foreach (var (indexed, onDisk) in new[] { ("Bin", "bin"), ("Сборка", "сборка") })
        {
            repo.WriteFile(indexed + "/Tool.txt", "one");
            repo.Run("add", "--force", indexed + "/Tool.txt");
            Directory.Move(Path.Combine(repo.RepoPath, indexed), Path.Combine(repo.RepoPath, "moved"));
            Directory.Move(Path.Combine(repo.RepoPath, "moved"), Path.Combine(repo.RepoPath, onDisk));
        }

        using var probe = new WatcherProbe(repo, repo.RepoPath, worktreeWatcher);

        await probe.WaitForEventAsync(attempt => Write(repo.RepoPath, "bin/Tool.txt", $"change {attempt}"));
        await probe.SettleAsync();
        await probe.WaitForEventAsync(attempt => Write(repo.RepoPath, "сборка/Tool.txt", $"change {attempt}"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FileAddedByForceInSubmodule_RaisesEventOnNextChange(bool worktreeWatcher)
    {
        using var library = CreateRepo("bin/\n");
        using var repo = CreateRepo("*.log\n");
        repo.Run("-c", "protocol.file.allow=always", "submodule", "add", "--quiet", library.RepoPath, "lib");
        repo.Commit("Add the submodule");
        repo.WriteFile("lib/bin/x.txt", "zero");
        using var probe = new WatcherProbe(repo, repo.RepoPath, worktreeWatcher);
        await probe.WriteIgnoredAsync("lib/bin/x.txt");
        repo.Run("-C", "lib", "add", "--force", "bin/x.txt");
        await probe.SettleAsync();

        await probe.WaitForEventAsync(attempt => Write(repo.RepoPath, "lib/bin/x.txt", $"change {attempt}"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RuleRemovedFromIgnoreFileWithOtherCase_FolderCountsAgain(bool worktreeWatcher)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var repo = CreateRepo(string.Empty);
        File.Delete(Path.Combine(repo.RepoPath, ".gitignore"));
        repo.WriteFile(".GitIgnore", "bin/\n");
        repo.WriteFile("bin/x", "zero");
        using var probe = new WatcherProbe(repo, repo.RepoPath, worktreeWatcher);
        await probe.WriteIgnoredAsync("bin/x");
        repo.WriteFile(".GitIgnore", "# no rules\n");
        await probe.SettleAsync();

        await probe.WaitForEventAsync(attempt => Write(repo.RepoPath, "bin/x", $"change {attempt}"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IgnoreFileChangeLostInOverflow_FolderCountsAgain(bool worktreeWatcher)
    {
        using var repo = CreateRepo("bin/\n");
        repo.WriteFile("bin/x", "zero");
        using var probe = new WatcherProbe(repo, repo.RepoPath, worktreeWatcher);
        await probe.WriteIgnoredAsync("bin/x");
        await probe.LoseEventsAsync(() => repo.WriteFile(".gitignore", "# no rules\n"));
        await probe.SettleAsync();

        await probe.WaitForEventAsync(attempt => Write(repo.RepoPath, "bin/x", $"change {attempt}"));
    }

    [Fact]
    public async Task TrackedFileRemovedFromIgnoredFolderOfLinkedWorktree_RaisesActivity()
    {
        using var repo = CreateRepo("bin/\n");
        for (var index = 0; index < 20; index++)
        {
            repo.WriteFile($"bin/{index}.txt", "one");
        }

        repo.Run("add", "--force", "bin");
        repo.Commit("Tracked files in an ignored folder");
        var tree = IgnoreRules.AddLinkedWorktree(repo);
        using var probe = new WatcherProbe(repo, tree, worktreeWatcher: true);

        await probe.WaitForEventAsync(attempt => repo.Run("-C", tree, "rm", "--quiet", $"bin/{attempt}.txt"));
    }

    [Fact]
    public async Task BackgroundStatusOfLinkedWorktree_RaisesNoActivity()
    {
        using var repo = CreateRepo("bin/\n");
        var tree = IgnoreRules.AddLinkedWorktree(repo);
        using var probe = new WatcherProbe(repo, tree, worktreeWatcher: true);
        await probe.WaitForEventAsync(attempt => Write(tree, "src/a.txt", $"change {attempt}"));
        // The same content with a new time is what makes "git status" write the index.
        File.SetLastWriteTimeUtc(Path.Combine(tree, ".gitignore"), DateTime.UtcNow.AddMinutes(-1));
        await probe.SettleAsync();

        await new WorktreeOps(repo.Runner).ReadStatusAsync(tree);

        await probe.AssertQuietAsync();
    }

    private static TempRepo CreateRepo(string rules)
    {
        var repo = WatcherProbe.CreateRepo();
        repo.WriteFile(".gitignore", rules);
        repo.Commit("Add the ignore rules");
        return repo;
    }
}
