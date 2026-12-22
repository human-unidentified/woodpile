using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class ShortcutLettersTests
{
    [Fact]
    public void Letters_AreUnique()
    {
        Assert.Equal(ShortcutLetters.All.Count, ShortcutLetters.All.Distinct().Count());
    }

    [Fact]
    public void Letters_DoNotUseReservedShiftShortcuts()
    {
        Assert.Empty(ShortcutLetters.All.Intersect(ShortcutLetters.Reserved));
    }
}
