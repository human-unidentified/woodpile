using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

internal static class MergeSequencerTestHelpers
{
    public static string CreateFeatureCommit(TempRepo repo, string file, string content) =>
        SharedStart.CopyTo(repo, $"{nameof(CreateFeatureCommit)} {file} {content}", start =>
        {
            start.WriteFile("file.txt", "base");
            start.Commit("Base");
            start.Branch("feature");
            start.Checkout("feature");
            start.WriteFile(file, content);
            start.Commit("Feature change");
            var tip = Head(start, "HEAD");
            start.Checkout("main");
            return tip;
        });

    // Leaves main with "main" in file.txt. The returned commit on "feature" sets file.txt to "feature".
    public static string CreateConflictingCommit(TempRepo repo, string branch) =>
        SharedStart.CopyTo(repo, $"{nameof(CreateConflictingCommit)} {branch}", start =>
        {
            start.WriteFile("file.txt", "base");
            start.Commit("Base");
            start.Branch(branch);
            start.Checkout(branch);
            start.WriteFile("file.txt", "feature");
            start.Commit("Feature change");
            var tip = Head(start, "HEAD");
            start.Checkout("main");
            start.WriteFile("file.txt", "main");
            start.Commit("Main change");
            return tip;
        });

    // HEAD has "second" in file.txt. Reverting the returned commit ("first") conflicts.
    public static string CreateRevertConflict(TempRepo repo) =>
        SharedStart.CopyTo(repo, nameof(CreateRevertConflict), start =>
        {
            start.WriteFile("file.txt", "base");
            start.Commit("Base");
            start.WriteFile("file.txt", "first");
            start.Commit("First change");
            var target = Head(start, "HEAD");
            start.WriteFile("file.txt", "second");
            start.Commit("Second change");
            return target;
        });

    public static Task<RepoState> ReadStateAsync(TempRepo repo) =>
        new StatusParser(repo.Runner).ReadStateAsync(repo.RepoPath);

    public static string Head(TempRepo repo, string reference) =>
        repo.Run("rev-parse", reference).StandardOutput.Trim();
}
