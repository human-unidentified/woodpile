using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Fixtures;

[Trait("Category", "Integration")]
public sealed class TempRepoTests
{
    [Fact]
    public void TempRepo_CreatesRepositoryWithCommitsAndBranches()
    {
        string repoPath;
        using (var repo = new TempRepo())
        {
            repoPath = repo.RepoPath;
            repo.WriteFile("README.md", "first");
            repo.Commit("Initial commit");
            repo.Branch("feature/test");
            repo.Checkout("feature/test");
            repo.WriteFile("feature.txt", "feature");
            repo.Commit("Feature commit");

            var status = repo.Run("status", "--porcelain=v2", "--branch");
            Assert.Equal(0, status.ExitCode);
            Assert.Contains("# branch.head feature/test", status.StandardOutput);

            var log = repo.Run("log", "--format=%s");
            Assert.Contains("Feature commit", log.StandardOutput);
            Assert.Contains("Initial commit", log.StandardOutput);
        }

        Assert.False(Directory.Exists(repoPath));
    }

    // "diff-index" does not refresh the index, so it shows every file whose file data the copy changed.
    [Fact]
    public void SharedStart_GivesCleanIndependentCopies()
    {
        static void Build(TempRepo start)
        {
            start.WriteFile("a.txt", "one");
            start.Commit("First");
        }

        using var first = SharedStart.Create(nameof(TempRepoTests), Build);
        first.WriteFile("a.txt", "two");
        using var second = SharedStart.Create(nameof(TempRepoTests), Build);

        Assert.Equal(string.Empty, second.Run("diff-index", "HEAD").StandardOutput);
        Assert.Contains("a.txt", first.Run("diff-index", "HEAD").StandardOutput);
    }
}
