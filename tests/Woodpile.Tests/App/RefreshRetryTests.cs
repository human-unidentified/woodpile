using Woodpile.App.ViewModels;
using Woodpile.Git.Ops;

namespace Woodpile.Tests.App;

public sealed class RefreshRetryTests
{
    private const RepoChangeKind StatusAndRefs = RepoChangeKind.Status | RepoChangeKind.Refs;

    [Fact]
    public void FailedPart_RunsOnceMoreAndThenGivesOneMessage()
    {
        var retry = new RefreshRetry();

        Assert.Equal((RepoChangeKind.Status, false), retry.After(StatusAndRefs, RepoChangeKind.Status));
        Assert.Equal((RepoChangeKind.None, true), retry.After(RepoChangeKind.Status, RepoChangeKind.Status));
        Assert.Equal((RepoChangeKind.None, false), retry.After(StatusAndRefs, RepoChangeKind.Status));
    }

    [Fact]
    public void PartThatWorksAgain_StartsFromTheBeginning()
    {
        var retry = new RefreshRetry();
        retry.After(RepoChangeKind.Status, RepoChangeKind.Status);
        retry.After(RepoChangeKind.Status, RepoChangeKind.Status);

        Assert.Equal((RepoChangeKind.None, false), retry.After(RepoChangeKind.Status, RepoChangeKind.None));
        Assert.Equal((RepoChangeKind.Status, false), retry.After(RepoChangeKind.Status, RepoChangeKind.Status));
        Assert.Equal((RepoChangeKind.None, true), retry.After(RepoChangeKind.Status, RepoChangeKind.Status));
    }
}
