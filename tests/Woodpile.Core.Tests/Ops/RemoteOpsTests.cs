using Woodpile.Core.Git;
using Woodpile.Core.Ops;
using Woodpile.Core.Tests.Fixtures;

namespace Woodpile.Core.Tests.Ops;

public sealed class RemoteOpsTests
{
    [Theory]
    [InlineData("https://example.com/team/repo.git", "https://example.com/team/repo")]
    [InlineData("https://example.com/team/repo/", "https://example.com/team/repo")]
    [InlineData("git@example.com:team/repo.git", "https://example.com/team/repo")]
    [InlineData("ssh://git@example.com/team/repo.git", "https://example.com/team/repo")]
    [InlineData("not a url", null)]
    public void ToWebUrl_ConvertsRemoteUrls(string input, string? expected)
    {
        Assert.Equal(expected, RemoteOps.ToWebUrl(input));
    }

    [Fact]
    public async Task ReadRemoteUrlAsync_ReadsOriginOrFirstRemote()
    {
        using var repo = new TempRepo();
        repo.Run("remote", "add", "origin", "https://example.com/team/repo.git");
        var operations = new RemoteOps(repo.Runner);

        var url = await operations.ReadRemoteUrlAsync(repo.RepoPath);

        Assert.Equal("https://example.com/team/repo.git", url);
    }

    [Fact]
    public async Task ReadRemoteUrlAsync_NoRemotes_ReturnsNull()
    {
        using var repo = new TempRepo();
        var operations = new RemoteOps(repo.Runner);

        var url = await operations.ReadRemoteUrlAsync(repo.RepoPath);

        Assert.Null(url);
    }

    [Fact]
    public async Task PullWithOptionsAsync_FastForwardOnly_AddsFlag()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base commit");
        var barePath = Directory.CreateTempSubdirectory("woodpile-pullbare-").FullName;
        try
        {
            await repo.Runner.RunAsync(barePath, ["init", "--bare", "--quiet"]);
            repo.Run("remote", "add", "origin", barePath);
            repo.Run("push", "--quiet", "origin", "main");
            var log = new MemoryGitLog();
            var runner = new GitRunner(repo.Runner.ExecutablePath, log);

            await new RemoteOps(runner).PullWithOptionsAsync(
                repo.RepoPath,
                new PullOptions("origin", "main", FastForwardOnly: true));

            var entry = log.Entries.Last(logEntry => logEntry.Arguments.Contains("pull"));
            Assert.Contains("--ff-only", entry.Arguments);
            Assert.DoesNotContain("--rebase", entry.Arguments);
            Assert.DoesNotContain("--no-commit", entry.Arguments);
        }
        finally
        {
            if (Directory.Exists(barePath))
            {
                foreach (var file in Directory.EnumerateFiles(barePath, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }

                Directory.Delete(barePath, recursive: true);
            }
        }
    }
}
