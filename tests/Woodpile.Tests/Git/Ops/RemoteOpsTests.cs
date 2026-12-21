using Woodpile.Git.Ops;

namespace Woodpile.Tests.Git.Ops;

public sealed class RemoteOpsTests
{
    [Theory]
    [InlineData(
        "https://github.com/team/repo",
        "feature/x",
        "main",
        "https://github.com/team/repo/compare/main...feature%2Fx?expand=1")]
    [InlineData(
        "https://code.example.com/team/repo",
        "feature/x",
        "main",
        "https://code.example.com/team/repo")]
    [InlineData(
        "https://dev.azure.com/org/project/_git/repo",
        "feature/x",
        "main",
        "https://dev.azure.com/org/project/_git/repo/pullrequestcreate?sourceRef=feature%2Fx&targetRef=main")]
    [InlineData(
        "https://org.visualstudio.com/project/_git/repo",
        "feature/x",
        "main",
        "https://org.visualstudio.com/project/_git/repo/pullrequestcreate?sourceRef=feature%2Fx&targetRef=main")]
    [InlineData(
        "https://gitlab.com/group/repo",
        "feature/x",
        "main",
        "https://gitlab.com/group/repo/-/merge_requests/new?merge_request[source_branch]=feature%2Fx&merge_request[target_branch]=main")]
    [InlineData(
        "https://gitlab.example.com/group/repo",
        "feature/x",
        "main",
        "https://gitlab.example.com/group/repo/-/merge_requests/new?merge_request[source_branch]=feature%2Fx&merge_request[target_branch]=main")]
    [InlineData("not a url", "feature/x", "main", "not a url")]
    public void ToPullRequestUrl_UsesHostSpecificCompareUrls(
        string webUrl,
        string sourceBranch,
        string baseBranch,
        string expected)
    {
        Assert.Equal(expected, RemoteOps.ToPullRequestUrl(webUrl, sourceBranch, baseBranch));
    }

    [Fact]
    public void ToPullRequestUrl_EscapesBranchNames()
    {
        var url = RemoteOps.ToPullRequestUrl(
            "https://github.com/team/repo",
            "release/1.0 rc",
            "release/0.9");

        Assert.Equal(
            "https://github.com/team/repo/compare/release%2F0.9...release%2F1.0%20rc?expand=1",
            url);
    }
}
