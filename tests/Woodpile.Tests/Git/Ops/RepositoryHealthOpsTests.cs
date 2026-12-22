using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.Tests.Git.Ops;

public sealed class RepositoryHealthOpsTests
{
    [Theory]
    [InlineData(100, 50, true)]
    [InlineData(100, 100, true)]
    [InlineData(100, 101, false)]
    [InlineData(0, 0, true)]
    public void ShouldKeepFsmonitor_KeepsItUnlessStatusGotSlower(long before, long after, bool expected)
    {
        Assert.Equal(expected, RepositoryHealthOps.ShouldKeepFsmonitor(before, after));
    }

    [Fact]
    public void PlannedCommands_NothingEnabled_ListsEveryCommandInOrder()
    {
        var health = new RepositoryHealth(false, false, false, false);

        Assert.Equal(
            [
                "git config core.untrackedCache true",
                "git commit-graph write --reachable --changed-paths",
                "git config fetch.writeCommitGraph true",
                "git config core.fsmonitor true",
            ],
            RepositoryHealthOps.PlannedCommands(health, allowFsmonitor: true));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void PlannedCommands_SkipsStepsThatAreNotNeeded(bool fsmonitorEnabled, bool allowFsmonitor)
    {
        var health = new RepositoryHealth(fsmonitorEnabled, true, true, true);

        Assert.Equal(
            ["git config core.untrackedCache true", "git config fetch.writeCommitGraph true"],
            RepositoryHealthOps.PlannedCommands(health, allowFsmonitor));
    }
}
