using System.Collections.Concurrent;
using Woodpile.Tests.Fixtures;

namespace Woodpile.WindowTests.Fixtures;

/// <summary>
/// A repository state that many window tests need. The git commands run once per test run, and each test gets
/// its own copy. The state must not contain its own path (worktrees, submodules, remotes by path).
/// </summary>
internal static class RepoStart
{
    private static readonly ConcurrentDictionary<string, Lazy<string>> Starts = new();

    public static TempRepo Create(string key, Action<TempRepo> build)
    {
        var path = Starts.GetOrAdd(key, _ => new(() => Build(build))).Value;
        var repo = new TempRepo();
        repo.CopyFrom(path);
        return repo;
    }

    private static string Build(Action<TempRepo> build)
    {
        var start = new TempRepo();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => start.Dispose();
        // A build that blocks on async code must not run on the synchronization context of xUnit.
        Task.Run(() => build(start)).GetAwaiter().GetResult();
        if (Directory.Exists(Path.Combine(start.RepoPath, ".git", "worktrees"))
            || Directory.Exists(Path.Combine(start.RepoPath, ".git", "modules")))
        {
            throw new InvalidOperationException("A shared start state cannot have worktrees or submodules.");
        }

        return start.RepoPath;
    }
}
