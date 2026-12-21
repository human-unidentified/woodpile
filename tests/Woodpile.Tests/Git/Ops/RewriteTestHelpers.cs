using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

internal static class RewriteTestHelpers
{
    // Reword of HEAD uses "commit --amend" and never starts the editor.
    public const string UnusedEditor = "unused-editor";

    public static void CreateFourCommits(TempRepo repo)
    {
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        repo.WriteFile("file.txt", "two\n");
        repo.Commit("Second");
        repo.WriteFile("file.txt", "three\n");
        repo.Commit("Third");
        repo.WriteFile("file.txt", "four\n");
        repo.Commit("Fourth");
    }

    public static string[] Subjects(TempRepo repo) =>
        repo.Run("log", "--reverse", "--format=%s")
            .StandardOutput
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

    public static string ReadText(TempRepo repo, string relativePath) =>
        File.ReadAllText(Path.Combine(repo.RepoPath, relativePath));

    public static string Head(TempRepo repo) =>
        repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
}
