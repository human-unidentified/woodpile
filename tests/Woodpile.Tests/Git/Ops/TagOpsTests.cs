using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class TagOpsTests
{
    [Fact]
    public async Task CreateLightweightTag_AtSelectedCommit()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("First commit");
        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("file.txt", "two");
        repo.Commit("Second commit");
        var operations = new TagOps(repo.Runner);

        await operations.CreateAsync(repo.RepoPath, "v1.0", first, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(first, repo.Run("rev-parse", "refs/tags/v1.0").StandardOutput.Trim());
        Assert.Equal("commit", repo.Run("cat-file", "-t", "refs/tags/v1.0").StandardOutput.Trim());
    }

    [Fact]
    public async Task CreateAnnotatedTag_StoresMessage()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("First commit");
        var commit = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var operations = new TagOps(repo.Runner);

        await operations.CreateAsync(repo.RepoPath, "release/1.0", commit, "Release 1.0", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("tag", repo.Run("cat-file", "-t", "refs/tags/release/1.0").StandardOutput.Trim());
        var contents = repo.Run("for-each-ref", "--format=%(contents)", "refs/tags/release/1.0").StandardOutput;
        Assert.Contains("Release 1.0", contents);
        var peeled = repo.Run("rev-parse", "refs/tags/release/1.0^{}").StandardOutput.Trim();
        Assert.Equal(commit, peeled);
    }

    [Fact]
    public async Task CreateTag_InvalidName_ThrowsGitException()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("First commit");
        var operations = new TagOps(repo.Runner);

        Assert.True(await operations.IsValidNameAsync(repo.RepoPath, "release/1.0", TestContext.Current.CancellationToken));
        Assert.False(await operations.IsValidNameAsync(repo.RepoPath, "bad..name", TestContext.Current.CancellationToken));
        Assert.False(await operations.IsValidNameAsync(repo.RepoPath, "bad name", TestContext.Current.CancellationToken));
        Assert.False(await operations.IsValidNameAsync(repo.RepoPath, " ", TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<GitException>(() => operations.CreateAsync(repo.RepoPath, "bad..name", cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task PushAndDeleteRemote_WorkWithNamedRemote()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("First commit");
        var barePath = Directory.CreateTempSubdirectory("woodpile-tagremote-").FullName;
        try
        {
            await repo.Runner.RunAsync(barePath, ["init", "--bare", "--quiet"], cancellationToken: TestContext.Current.CancellationToken);
            repo.Run("remote", "add", "upstream", barePath);
            var operations = new TagOps(repo.Runner);
            await operations.CreateAsync(repo.RepoPath, "v3.0", cancellationToken: TestContext.Current.CancellationToken);

            await operations.PushAsync(repo.RepoPath, "upstream", "v3.0", cancellationToken: TestContext.Current.CancellationToken);
            var remoteTags = (await repo.Runner.RunAsync(barePath, ["tag", "--list"], cancellationToken: TestContext.Current.CancellationToken)).StandardOutput;
            Assert.Contains("v3.0", remoteTags);

            await operations.DeleteRemoteAsync(repo.RepoPath, "upstream", "v3.0", repo.Run("rev-parse", "v3.0").StandardOutput.Trim(), cancellationToken: TestContext.Current.CancellationToken);
            remoteTags = (await repo.Runner.RunAsync(barePath, ["tag", "--list"], cancellationToken: TestContext.Current.CancellationToken)).StandardOutput;
            Assert.DoesNotContain("v3.0", remoteTags);
        }
        finally
        {
            TestDirectory.Delete(barePath);
        }
    }

    [Fact]
    public async Task PushDeleteAndDeleteRemote_WorkWithLocalBareRemote()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("First commit");
        var barePath = Directory.CreateTempSubdirectory("woodpile-tagbare-").FullName;
        try
        {
            await repo.Runner.RunAsync(barePath, ["init", "--bare", "--quiet"], cancellationToken: TestContext.Current.CancellationToken);
            repo.Run("remote", "add", "origin", barePath);
            var operations = new TagOps(repo.Runner);
            await operations.CreateAsync(repo.RepoPath, "v2.0", cancellationToken: TestContext.Current.CancellationToken);

            await operations.PushAsync(repo.RepoPath, "origin", "v2.0", cancellationToken: TestContext.Current.CancellationToken);
            var remoteTags = (await repo.Runner.RunAsync(barePath, ["tag", "--list"], cancellationToken: TestContext.Current.CancellationToken)).StandardOutput;
            Assert.Contains("v2.0", remoteTags);

            await operations.DeleteRemoteAsync(repo.RepoPath, "origin", "v2.0", repo.Run("rev-parse", "v2.0").StandardOutput.Trim(), cancellationToken: TestContext.Current.CancellationToken);
            remoteTags = (await repo.Runner.RunAsync(barePath, ["tag", "--list"], cancellationToken: TestContext.Current.CancellationToken)).StandardOutput;
            Assert.DoesNotContain("v2.0", remoteTags);

            await operations.DeleteAsync(repo.RepoPath, "v2.0", cancellationToken: TestContext.Current.CancellationToken);
            Assert.DoesNotContain("v2.0", repo.Run("tag", "--list").StandardOutput);
        }
        finally
        {
            TestDirectory.Delete(barePath);
        }
    }
}
