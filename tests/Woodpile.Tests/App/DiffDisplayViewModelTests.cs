using Woodpile.App.ViewModels;
using Woodpile.Git.Model;

namespace Woodpile.Tests.App;

public sealed class DiffDisplayViewModelTests
{
    [Theory]
    [InlineData(false, false, DiffWhitespace.Exact, "Diff options")]
    [InlineData(true, false, DiffWhitespace.IgnoreLineEndings, "Diff options. Some changes are hidden.")]
    [InlineData(false, true, DiffWhitespace.IgnoreAll, "Diff options. Some changes are hidden.")]
    [InlineData(true, true, DiffWhitespace.IgnoreAll, "Diff options. Some changes are hidden.")]
    public void IgnoreOptions_GiveTheWhitespaceModeAndTheToolTip(bool lineEndings, bool whitespace, DiffWhitespace expected, string toolTip)
    {
        var display = new DiffDisplayViewModel
        {
            IgnoreLineEndingChanges = lineEndings,
            IgnoreWhitespaceChanges = whitespace,
        };

        Assert.Equal(expected, display.Whitespace);
        Assert.Equal(expected != DiffWhitespace.Exact, display.HidesChanges);
        Assert.Equal(toolTip, display.OptionsToolTip);

        display.ShowHiddenChanges();

        Assert.Equal(DiffWhitespace.Exact, display.Whitespace);
    }

    [Fact]
    public void CompactLineHeight_DoesNotHideChangesOrChangeTheOptionsAccessibleName()
    {
        var display = new DiffDisplayViewModel();

        Assert.False(display.CompactLineHeight);

        display.CompactLineHeight = true;

        Assert.True(display.CompactLineHeight);
        Assert.False(display.HidesChanges);
        Assert.Equal("Diff options", display.OptionsToolTip);
        Assert.Equal("Diff options", display.OptionsName);
    }
}
