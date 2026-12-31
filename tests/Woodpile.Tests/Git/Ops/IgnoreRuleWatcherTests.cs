using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Fixtures.IgnoreRules;
using static Woodpile.Tests.Fixtures.WatcherProbe;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class IgnoreRuleWatcherTests
{
    [Theory]
    [MemberData(nameof(RuleSources))]
    public async Task RuleRemoved_FolderCountsAgain(IgnoreSource source, bool linked, bool worktreeWatcher)
    {
        using var repo = CreateRepo();
        var tree = linked ? AddLinkedWorktree(repo) : repo.RepoPath;
        var folder = Ignore(repo, tree, source);
        using var watch = new WatcherProbe(repo, tree, worktreeWatcher);
        Write(tree, folder + "/x.dll", "one");
        await watch.WaitForCommandAsync("check-ignore");
        await watch.AssertQuietAsync();

        File.WriteAllText(RuleFile(repo, tree, source), "# no rules\n");
        await watch.SettleAsync();
        // No watcher of a worktree sees a rule file in the git folder, so only the end of the reuse time helps.
        if (worktreeWatcher && source is IgnoreSource.InfoExclude or IgnoreSource.ExcludesFile)
        {
            watch.ExpireAnswers();
        }

        await watch.WaitForEventAsync(attempt => Write(tree, folder + "/x.dll", $"change {attempt}"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExcludesFileSettingChanged_UsesTheNewFile(bool worktreeWatcher)
    {
        using var repo = CreateRepo();
        var folder = Ignore(repo, repo.RepoPath, IgnoreSource.ExcludesFile);
        using var watch = new WatcherProbe(repo, repo.RepoPath, worktreeWatcher);
        Write(repo.RepoPath, folder + "/x.dll", "one");
        await watch.WaitForCommandAsync("check-ignore");
        await watch.AssertQuietAsync();

        repo.Run("config", "core.excludesFile", Path.Combine(repo.RepoPath, ".git", "other-ignore"));
        await watch.SettleAsync();
        // No watcher of a worktree sees the config.
        if (worktreeWatcher)
        {
            watch.ExpireAnswers();
        }

        await watch.WaitForEventAsync(attempt => Write(repo.RepoPath, folder + "/x.dll", $"change {attempt}"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FileAddedToIgnoredFolderByForce_RaisesEventOnNextChange(bool worktreeWatcher)
    {
        using var repo = CreateRepo();
        repo.WriteFile(".gitignore", "bin/\n");
        using var watch = new WatcherProbe(repo, repo.RepoPath, worktreeWatcher);
        Write(repo.RepoPath, "bin/x.txt", "one");
        await watch.WaitForCommandAsync("check-ignore");
        await watch.AssertQuietAsync();

        await watch.ChangeAndSettleAsync(() => repo.Run("add", "--force", "bin/x.txt"));

        await watch.WaitForEventAsync(attempt => repo.WriteFile("bin/x.txt", $"change {attempt}"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IgnoreFileThatIgnoresItself_RaisesEvent(bool worktreeWatcher)
    {
        using var repo = CreateRepo();
        using var watch = new WatcherProbe(repo, repo.RepoPath, worktreeWatcher);

        await watch.WaitForEventAsync(attempt => Write(repo.RepoPath, "src/.gitignore", $"*\n# {attempt}\n"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NegatedRule_NewFileRaisesEvent(bool worktreeWatcher)
    {
        using var repo = CreateRepo();
        repo.WriteFile(".gitignore", "logs/*\n!logs/keep.txt\n");
        // A new folder that no rule matches counts as a change, so it exists before the watcher starts.
        repo.WriteFile("logs/a.log", "zero");
        using var watch = new WatcherProbe(repo, repo.RepoPath, worktreeWatcher);
        Write(repo.RepoPath, "logs/a.log", "one");
        await watch.WaitForCommandAsync("check-ignore");
        await watch.AssertQuietAsync();

        await watch.WaitForEventAsync(attempt => Write(repo.RepoPath, "logs/keep.txt", $"change {attempt}"));
    }

    public static TheoryData<IgnoreSource, bool, bool> RuleSources()
    {
        var data = new TheoryData<IgnoreSource, bool, bool>();
        foreach (var source in Enum.GetValues<IgnoreSource>())
        {
            data.Add(source, false, false);
        }

        data.Add(IgnoreSource.InfoExclude, true, true);
        data.Add(IgnoreSource.ExcludesFile, true, true);
        return data;
    }
}
