using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

internal static class RewriteTestHelpers
{
    // Reword of HEAD uses "commit --amend" and never starts the editor.
    public const string UnusedEditor = "unused-editor";

    public static void CreateFourCommits(TempRepo repo) =>
        SharedStart.CopyTo(repo, nameof(CreateFourCommits), start =>
        {
            start.WriteFile("file.txt", "one\n");
            start.Commit("First");
            start.WriteFile("file.txt", "two\n");
            start.Commit("Second");
            start.WriteFile("file.txt", "three\n");
            start.Commit("Third");
            start.WriteFile("file.txt", "four\n");
            start.Commit("Fourth");
        });

    public static string[] Subjects(TempRepo repo) =>
        repo.Run("log", "--reverse", "--format=%s")
            .StandardOutput
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

    public static string ReadText(TempRepo repo, string relativePath) =>
        File.ReadAllText(Path.Combine(repo.RepoPath, relativePath));

    public static string Head(TempRepo repo) =>
        repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
}
