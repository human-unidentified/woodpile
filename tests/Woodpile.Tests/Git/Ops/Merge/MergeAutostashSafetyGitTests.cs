using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class MergeAutostashSafetyGitTests
{
    [Theory]
    [InlineData("abort", true)]
    [InlineData("prepared", true)]
    [InlineData("message", true)]
    [InlineData("commit", true)]
    [InlineData("abort", false)]
    [InlineData("prepared", false)]
    [InlineData("message", false)]
    [InlineData("commit", false)]
    public async Task MergeAutostash_ProtectsIgnoredFiles(string operation, bool collision)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".gitignore", "*.local\n");
        repo.WriteFile("conflict.txt", "base\n");
        repo.Commit("Base");
        repo.Run("switch", "-c", "side");
        repo.WriteFile("conflict.txt", "side\n");
        repo.Commit("Side");
        repo.Run("switch", "main");
        repo.WriteFile("conflict.txt", "main\n");
        repo.Commit("Main");
        repo.Run("config", "merge.autostash", "true");
        repo.WriteFile("saved.local", "stash\n");
        repo.Run("add", "-f", "--", "saved.local");
        var merge = await repo.Runner.RunAsync(repo.RepoPath, ["merge", "side"], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(0, merge.ExitCode);
        repo.WriteFile("conflict.txt", "resolved\n");
        repo.Run("add", "--", "conflict.txt");
        var local = collision ? "saved.local" : "other.local";
        repo.WriteFile(local, "local bytes\n");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        var index = File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index"));
        var autostash = File.ReadAllText(Path.Combine(repo.RepoPath, ".git", "MERGE_AUTOSTASH"));
        var ops = new MergeOps(repo.Runner);

        Task RunAsync() => operation switch
        {
            "abort" => ops.AbortAsync(repo.RepoPath, RepoState.Merging),
            "prepared" => ops.ContinueAsync(repo.RepoPath, RepoState.Merging),
            "message" => ops.ContinueAsync(repo.RepoPath, RepoState.Merging, message: "Custom message"),
            _ => new CommitOps(repo.Runner).CommitAsync(repo.RepoPath, "Custom message"),
        };

        if (collision)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(RunAsync);
            Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
            Assert.Equal(index, File.ReadAllBytes(Path.Combine(repo.RepoPath, ".git", "index")));
            Assert.Equal(autostash, File.ReadAllText(Path.Combine(repo.RepoPath, ".git", "MERGE_AUTOSTASH")));
            Assert.True(File.Exists(Path.Combine(repo.RepoPath, ".git", "MERGE_HEAD")));
        }
        else
        {
            await RunAsync();
        }

        Assert.Equal("local bytes\n", File.ReadAllText(Path.Combine(repo.RepoPath, local)));
    }
}
