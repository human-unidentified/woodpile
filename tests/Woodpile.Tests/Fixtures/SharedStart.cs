using System.Collections.Concurrent;

namespace Woodpile.Tests.Fixtures;

/// <summary>
/// A start state that many tests need. The git commands run once per test run, and each test gets a copy
/// of the folder. The start state must not contain its own path (worktrees, submodules, remotes by path).
/// </summary>
internal static class SharedStart
{
    private static readonly ConcurrentDictionary<string, Lazy<(string Path, object? Result)>> Starts = new();

    public static TempRepo Create(string key, Action<TempRepo> build)
    {
        var repo = new TempRepo();
        CopyTo(repo, key, build);
        return repo;
    }

    public static void CopyTo(TempRepo repo, string key, Action<TempRepo> build) =>
        CopyTo(repo, key, start =>
        {
            build(start);
            return true;
        });

    /// <summary>Fills a new repository. Returns what <paramref name="build"/> returned, for example a ref name.</summary>
    public static T CopyTo<T>(TempRepo repo, string key, Func<TempRepo, T> build)
    {
        var (path, result) = Starts.GetOrAdd(key, _ => new(() => Build(build))).Value;
        repo.CopyFrom(path);
        return (T)result!;
    }

    private static (string, object?) Build<T>(Func<TempRepo, T> build)
    {
        var start = new TempRepo();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => start.Dispose();
        // Task.Run: a build that blocks on async code must not run on the synchronization context of xUnit.
        var result = Task.Run(() => build(start)).GetAwaiter().GetResult();
        if (Directory.Exists(Path.Combine(start.RepoPath, ".git", "worktrees"))
            || Directory.Exists(Path.Combine(start.RepoPath, ".git", "modules")))
        {
            throw new InvalidOperationException("A shared start state cannot have worktrees or submodules.");
        }

        return (start.RepoPath, result);
    }
}
