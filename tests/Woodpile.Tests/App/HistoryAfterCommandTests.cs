using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.Tests.App;

public sealed class HistoryAfterCommandTests
{
    private static readonly HistoryTips? Tips = HistoryTips.Create(allBranches: true, [], "a1", string.Empty);

    [Theory]
    [InlineData(RepoChangeKind.None, false)]
    [InlineData(RepoChangeKind.Worktrees, false)]
    [InlineData(RepoChangeKind.Submodules, false)]
    [InlineData(RepoChangeKind.Refs, true)]
    [InlineData(RepoChangeKind.Status, true)]
    [InlineData(RefreshParts.All, true)]
    public void SameTips_LoadOnlyWhenTheReadOfHeadOrRefsFailed(RepoChangeKind failedParts, bool expected) =>
        Assert.Equal(expected, HistoryAfterCommand.NeedsLoad(Tips, Tips, failedParts));

    [Fact]
    public void AfterAFailedLoad_TheHistoryLoads() =>
        Assert.True(HistoryAfterCommand.NeedsLoad(null, Tips, RepoChangeKind.None));
}
