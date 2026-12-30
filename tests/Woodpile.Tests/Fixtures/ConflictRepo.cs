using Woodpile.Git.Running;

namespace Woodpile.Tests.Fixtures;

/// <summary>The branches "one" and "two" conflict with "main" and with each other. Each has two commits.</summary>
internal static class ConflictRepo
{
    public static TempRepo Create() =>
        SharedStart.Create(nameof(ConflictRepo), repo =>
        {
            repo.WriteFile("a.txt", "first");
            repo.WriteFile("b.txt", "first");
            repo.Commit("Add files");
            foreach (var branch in new[] { "one", "two" })
            {
                repo.Run("checkout", "--quiet", "-b", branch, "main");
                repo.WriteFile("a.txt", branch);
                repo.Commit($"Change a in {branch}");
                repo.WriteFile("b.txt", branch);
                repo.Commit($"Change b in {branch}");
            }

            repo.Checkout("main");
            repo.WriteFile("a.txt", "main");
            repo.Commit("Change a in main");
            repo.WriteFile("b.txt", "main");
            repo.Commit("Change b in main");
        });

    public static void RunConflict(TempRepo repo, params string[] arguments) =>
        Assert.Throws<GitException>(() => repo.Run(arguments));
}
