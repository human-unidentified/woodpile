using Woodpile.App.ViewModels;
using Woodpile.Git.Model;

namespace Woodpile.Tests.App;

public sealed class DiffFindTests
{
    [Fact]
    public void FindsTwoMatchesOnOneLine()
    {
        var lines = new[] { new DiffLine(DiffLineKind.Context, 1, 1, "one two one") };

        Assert.Equal([(0, 0, 3), (0, 8, 3)], DiffFind.FindMatches(lines, "one", false));
    }

    [Fact]
    public void HonorsCaseAndFindsCyrillic()
    {
        var lines = new[] { new DiffLine(DiffLineKind.Context, 1, 1, "Привет привет") };

        Assert.Equal([(0, 0, 6), (0, 7, 6)], DiffFind.FindMatches(lines, "привет", false));
        Assert.Equal([(0, 7, 6)], DiffFind.FindMatches(lines, "привет", true));
    }

    [Fact]
    public void EmptyTextHasNoMatches()
    {
        var lines = new[] { new DiffLine(DiffLineKind.Context, 1, 1, "text") };

        Assert.Empty(DiffFind.FindMatches(lines, "", false));
    }
}
