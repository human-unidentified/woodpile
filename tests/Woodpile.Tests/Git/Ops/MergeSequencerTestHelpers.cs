using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

internal static class MergeSequencerTestHelpers
{
    public static string CreateFeatureCommit(TempRepo repo, string file, string content)
    {
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.Branch("feature");
        repo.Checkout("feature");
        repo.WriteFile(file, content);
        repo.Commit("Feature change");
        var tip = Head(repo, "HEAD");
        repo.Checkout("main");
        return tip;
    }

    // Leaves main with "main" in file.txt. The returned commit on "feature" sets file.txt to "feature".
    public static string CreateConflictingCommit(TempRepo repo, string branch)
    {
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.Branch(branch);
        repo.Checkout(branch);
        repo.WriteFile("file.txt", "feature");
        repo.Commit("Feature change");
        var tip = Head(repo, "HEAD");
        repo.Checkout("main");
        repo.WriteFile("file.txt", "main");
        repo.Commit("Main change");
        return tip;
    }

    // HEAD has "second" in file.txt. Reverting the returned commit ("first") conflicts.
    public static string CreateRevertConflict(TempRepo repo)
    {
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "first");
        repo.Commit("First change");
        var target = Head(repo, "HEAD");
        repo.WriteFile("file.txt", "second");
        repo.Commit("Second change");
        return target;
    }

    public static Task<RepoState> ReadStateAsync(TempRepo repo) =>
        new StatusParser(repo.Runner).ReadStateAsync(repo.RepoPath);

    public static string Head(TempRepo repo, string reference) =>
        repo.Run("rev-parse", reference).StandardOutput.Trim();
}
