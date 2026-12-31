using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

/// <summary>A force push in another clone rewrote commits that the current branch already had.</summary>
internal static class RewrittenUpstream
{
    public const string Reworded = "Add a, reworded";

    /// <summary>
    /// Pushes "Add a" and, with <paramref name="dropSecond"/>, "Add b". Another clone rewords "Add a", removes "Add b"
    /// and force pushes. Then the current branch gets "Add c" and fetches.
    /// </summary>
    /// <param name="repo">A repository of <see cref="RemoteTestHelpers.SeedRemote"/>.</param>
    /// <param name="fetch">False leaves the force push for the pull to fetch.</param>
    public static void Create(TempRepo repo, TempRepo other, bool dropSecond = false, bool fetch = true)
    {
        Commit(repo, "a");
        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        if (dropSecond)
        {
            Commit(repo, "b");
        }

        repo.Run("push", "--quiet", "origin", "main");
        other.Run("fetch", "--quiet", "origin");
        other.Run("reset", "--quiet", "--hard", first);
        other.Run("commit", "--quiet", "--amend", "-m", Reworded);
        other.Run("push", "--quiet", "--force", "origin", "main");
        Commit(repo, "c");
        if (fetch)
        {
            repo.Run("fetch", "--quiet");
        }
    }

    public static void Commit(TempRepo repo, string name)
    {
        repo.WriteFile($"{name}.txt", name);
        repo.Commit($"Add {name}");
    }
}
