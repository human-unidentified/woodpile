using Woodpile.Core.Model;

namespace Woodpile.Core.Tests.Model;

public sealed class ModelsTests
{
    [Fact]
    public void Commit_ShortSha_ReturnsFirstEightCharacters()
    {
        var commit = new Commit(
            "0123456789abcdef0123456789abcdef01234567",
            [],
            "Author",
            "author@example.com",
            DateTimeOffset.UnixEpoch,
            "Subject");

        Assert.Equal("01234567", commit.ShortSha);
    }

    [Fact]
    public void HistoryScope_Factories_CreateExpectedScopes()
    {
        Assert.True(HistoryScope.AllBranches.All);
        Assert.Empty(HistoryScope.AllBranches.Revisions);

        var current = HistoryScope.ForRevisions("HEAD", "origin/main", "main");
        Assert.False(current.All);
        Assert.Equal(["HEAD", "origin/main", "main"], current.Revisions);
    }
}
