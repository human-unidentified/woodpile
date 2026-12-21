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
}
