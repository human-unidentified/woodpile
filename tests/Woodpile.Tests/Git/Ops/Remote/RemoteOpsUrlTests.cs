using Woodpile.Git.Ops;

namespace Woodpile.Tests.Git.Ops;

public sealed class RemoteOpsUrlTests
{
    [Theory]
    [InlineData("https://github.com/team/repo.git", "https://github.com/team/repo")]
    [InlineData("https://github.com/team/repo", "https://github.com/team/repo")]
    [InlineData("git@github.com:team/repo.git", "https://github.com/team/repo")]
    [InlineData("git@github.com:team/repo", "https://github.com/team/repo")]
    [InlineData("ssh://git@github.com:2222/team/repo.git", "https://github.com/team/repo")]
    [InlineData("ssh://git@github.com:2222/team/repo", "https://github.com/team/repo")]
    [InlineData("https://dev.azure.com/org/project/_git/repo.git", "https://dev.azure.com/org/project/_git/repo")]
    [InlineData("https://dev.azure.com/org/project/_git/repo", "https://dev.azure.com/org/project/_git/repo")]
    [InlineData("ssh.dev.azure.com:v3/org/project/repo.git", "https://dev.azure.com/org/project/_git/repo")]
    [InlineData("ssh.dev.azure.com:v3/org/project/repo", "https://dev.azure.com/org/project/_git/repo")]
    [InlineData("git@ssh.dev.azure.com:v3/org/project/repo.git", "https://dev.azure.com/org/project/_git/repo")]
    [InlineData("git@ssh.dev.azure.com:v3/org/project/repo", "https://dev.azure.com/org/project/_git/repo")]
    [InlineData("https://gitlab.com/group/repo.git", "https://gitlab.com/group/repo")]
    [InlineData("https://gitlab.com/group/repo", "https://gitlab.com/group/repo")]
    [InlineData("git@gitlab.com:group/repo.git", "https://gitlab.com/group/repo")]
    [InlineData("git@gitlab.com:group/repo", "https://gitlab.com/group/repo")]
    [InlineData("https://example.com/team/repo/", "https://example.com/team/repo")]
    [InlineData("https://user:token@example.com/team/repo.git", "https://example.com/team/repo")]
    [InlineData("http://user:secret@example.com/team/repo", "http://example.com/team/repo")]
    [InlineData("ssh://git@example.com/team/repo.git", "https://example.com/team/repo")]
    public void ToWebUrl_ConvertsRemoteUrls(string input, string expected)
    {
        Assert.Equal(expected, RemoteOps.ToWebUrl(input));
    }

    [Fact]
    public void ToWebUrl_NullOrBlank_ReturnsNull()
    {
        Assert.Null(RemoteOps.ToWebUrl(null));
        Assert.Null(RemoteOps.ToWebUrl(string.Empty));
        Assert.Null(RemoteOps.ToWebUrl("   "));
    }

    [Theory]
    [InlineData("not a url")]
    [InlineData("file:///C:/repo.git")]
    public void ToWebUrl_UnsupportedRemote_ReturnsNull(string input)
    {
        Assert.Null(RemoteOps.ToWebUrl(input));
    }

    [Theory]
    [InlineData("git@github.com:team/repo.git", "https://github.com/team/repo/compare/main...feature%2Fx?expand=1")]
    [InlineData("https://user@github.com/team/repo.git", "https://github.com/team/repo/compare/main...feature%2Fx?expand=1")]
    [InlineData("ssh://git@github.com:22/team/repo.git", "https://github.com/team/repo/compare/main...feature%2Fx?expand=1")]
    [InlineData("https://dev.azure.com/org/project/_git/repo", "https://dev.azure.com/org/project/_git/repo/pullrequestcreate?sourceRef=feature%2Fx&targetRef=main")]
    [InlineData("git@ssh.dev.azure.com:v3/org/project/repo", "https://dev.azure.com/org/project/_git/repo/pullrequestcreate?sourceRef=feature%2Fx&targetRef=main")]
    [InlineData("https://tfs.example.com/tfs/DefaultCollection/Project/_git/repo", "https://tfs.example.com/tfs/DefaultCollection/Project/_git/repo/pullrequestcreate?sourceRef=feature%2Fx&targetRef=main")]
    [InlineData("https://user@tfs.example.com:8443/tfs/Coll/Project%20One/_git/repo", "https://tfs.example.com:8443/tfs/Coll/Project%20One/_git/repo/pullrequestcreate?sourceRef=feature%2Fx&targetRef=main")]
    [InlineData("ssh://tfs.example.com:22/tfs/Coll/Project/_git/repo", "https://tfs.example.com/tfs/Coll/Project/_git/repo/pullrequestcreate?sourceRef=feature%2Fx&targetRef=main")]
    [InlineData("ssh://user@tfs.example.com:22/tfs/Coll/Project/_git/repo", "https://tfs.example.com/tfs/Coll/Project/_git/repo/pullrequestcreate?sourceRef=feature%2Fx&targetRef=main")]
    public void PullRequestUrl_FromRemoteUrl_WorksForGitHubAndAzureDevOps(string remoteUrl, string expected)
    {
        var webUrl = RemoteOps.ToWebUrl(remoteUrl);

        Assert.NotNull(webUrl);
        Assert.Equal(expected, RemoteOps.ToPullRequestUrl(webUrl, "feature/x", "main"));
    }
}
