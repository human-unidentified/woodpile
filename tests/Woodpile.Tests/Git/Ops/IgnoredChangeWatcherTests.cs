using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Fixtures.IgnoreRules;
using static Woodpile.Tests.Fixtures.WatcherProbe;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class IgnoredChangeWatcherTests
{
    [Theory]
    [MemberData(nameof(Sources))]
    public async Task WriteInIgnoredFolder_RaisesNoEvent(IgnoreSource source, bool linked, bool worktreeWatcher)
    {
        using var repo = CreateRepo();
        var tree = linked ? AddLinkedWorktree(repo) : repo.RepoPath;
        var folder = Ignore(repo, tree, source);
        using var watch = new WatcherProbe(repo, tree, worktreeWatcher);

        // The folder appears after the watcher started, as on the first build.
        Write(tree, folder + "/Debug/x.dll", "one");
        await watch.WaitForCommandAsync("check-ignore");
        await watch.AssertQuietAsync();

        Write(tree, folder + "/Debug/x.dll", "two");
        Write(tree, folder + "/y.dll", "three");
        await watch.AssertQuietAsync();

        Directory.Delete(Path.Combine(tree, folder), recursive: true);
        await watch.AssertQuietAsync();

        // The watcher still works.
        await watch.WaitForEventAsync(attempt => Write(tree, "src/a.txt", $"change {attempt}"));
    }

    [Fact]
    public async Task ChangeThatGitShows_IsNoErrorInTheCommandLog()
    {
        using var repo = CreateRepo();
        using var probe = new WatcherProbe(repo, repo.RepoPath, worktreeWatcher: false);

        // "git check-ignore" ends with code 1 when no path is ignored.
        await probe.WaitForEventAsync(attempt => Write(repo.RepoPath, "src/a.txt", $"change {attempt}"));

        await probe.WaitForCommandAsync("check-ignore");
        Assert.Equal(0, probe.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangeOfTrackedFileInIgnoredFolder_RaisesEvent(bool worktreeWatcher)
    {
        using var repo = CreateRepo();
        repo.WriteFile(".gitignore", "bin/\n");
        repo.WriteFile("bin/tracked.txt", "one");
        repo.Run("add", "--force", "bin/tracked.txt", ".gitignore");
        repo.Run("commit", "--quiet", "-m", "Tracked file in an ignored folder");
        using var watch = new WatcherProbe(repo, repo.RepoPath, worktreeWatcher);

        Write(repo.RepoPath, "bin/x.dll", "one");
        await watch.WaitForCommandAsync("check-ignore");
        await watch.AssertQuietAsync();

        await watch.WaitForEventAsync(attempt => repo.WriteFile("bin/tracked.txt", $"change {attempt}"));
        await watch.SettleAsync();
        await watch.WaitForEventAsync(attempt => File.Delete(Path.Combine(repo.RepoPath, "bin", "tracked.txt")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WriteInIgnoredFolderOfSubmodule_RaisesNoEvent(bool worktreeWatcher)
    {
        using var repo = CreateRepo();
        using var library = CreateRepo();
        library.WriteFile(".gitignore", "out/\n");
        library.Commit("Ignore the output folder");
        repo.Run("-c", "protocol.file.allow=always", "submodule", "add", "--quiet", library.RepoPath, "lib");
        repo.Commit("Add the submodule");
        using var watch = new WatcherProbe(repo, repo.RepoPath, worktreeWatcher);

        Write(repo.RepoPath, "lib/out/x.dll", "one");
        await watch.WaitForCommandAsync("check-ignore");
        await watch.AssertQuietAsync();

        await watch.WaitForEventAsync(attempt => Write(repo.RepoPath, "lib/src/a.txt", $"change {attempt}"));
    }

    public static TheoryData<IgnoreSource, bool, bool> Sources()
    {
        var data = new TheoryData<IgnoreSource, bool, bool>();
        foreach (var source in Enum.GetValues<IgnoreSource>())
        {
            data.Add(source, false, false);
            data.Add(source, false, true);
        }

        // A linked worktree reads "info/exclude" from the common git folder.
        data.Add(IgnoreSource.InfoExclude, true, false);
        data.Add(IgnoreSource.InfoExclude, true, true);
        return data;
    }
}
