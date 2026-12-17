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
}
