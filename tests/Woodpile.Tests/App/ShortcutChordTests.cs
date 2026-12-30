using Avalonia.Input;
using Woodpile.App;

namespace Woodpile.Tests.App;

public sealed class ShortcutChordTests
{
    private static KeyModifiers Platform => Shortcuts.PlatformModifier;

    private static KeyModifiers NonPlatformModifier =>
        Platform == KeyModifiers.Meta ? KeyModifiers.Control : KeyModifiers.Meta;

    [Fact]
    public void PlainF5_Refreshes()
    {
        Assert.Equal("F5", ShortcutChord.From(Key.F5, KeyModifiers.None));
        Assert.Equal(ShortcutCommand.Refresh, ShortcutCatalog.Find(ShortcutChord.From(Key.F5, KeyModifiers.None)));
    }

    [Theory]
    [InlineData(KeyModifiers.Shift)]
    [InlineData(KeyModifiers.Alt)]
    public void F5WithShiftOrAlt_DoesNotRefresh(KeyModifiers modifiers)
    {
        Assert.Null(ShortcutCatalog.Find(ShortcutChord.From(Key.F5, modifiers)));
    }

    [Fact]
    public void F5WithPlatformModifier_DoesNotRefresh()
    {
        Assert.Equal("Ctrl+F5", ShortcutChord.From(Key.F5, Platform));
        Assert.Null(ShortcutCatalog.Find(ShortcutChord.From(Key.F5, Platform)));
    }

    [Fact]
    public void F5WithNonPlatformModifier_DoesNotRefresh()
    {
        var chord = ShortcutChord.From(Key.F5, NonPlatformModifier);

        Assert.NotEqual("F5", chord);
        Assert.Null(ShortcutCatalog.Find(chord));
        Assert.Null(ShortcutCatalog.Find(ShortcutChord.From(Key.F5, KeyModifiers.Control | KeyModifiers.Meta)));
    }

    [Fact]
    public void PlatformCombinations_MapToCommands()
    {
        Assert.Equal("Ctrl+Shift+F", ShortcutChord.From(Key.F, Platform | KeyModifiers.Shift));
        Assert.Equal(ShortcutCommand.Fetch, ShortcutCatalog.Find(ShortcutChord.From(Key.F, Platform | KeyModifiers.Shift)));
        Assert.Equal("Ctrl+Shift+L", ShortcutChord.From(Key.L, Platform | KeyModifiers.Shift));
        Assert.Equal(ShortcutCommand.Pull, ShortcutCatalog.Find(ShortcutChord.From(Key.L, Platform | KeyModifiers.Shift)));
        Assert.Equal("Ctrl+1", ShortcutChord.From(Key.D1, Platform));
        Assert.Equal(ShortcutCommand.LayoutBottom, ShortcutCatalog.Find(ShortcutChord.From(Key.D1, Platform)));
        Assert.Equal("Ctrl+1", ShortcutChord.From(Key.NumPad1, Platform));
        Assert.Equal(ShortcutCommand.LayoutBottom, ShortcutCatalog.Find(ShortcutChord.From(Key.NumPad1, Platform)));
        Assert.Equal(ShortcutCommand.LayoutRight, ShortcutCatalog.Find(ShortcutChord.From(Key.D2, Platform)));
        Assert.Equal(ShortcutCommand.LayoutOff, ShortcutCatalog.Find(ShortcutChord.From(Key.D3, Platform)));
        Assert.Equal(ShortcutCommand.FindInHistory, ShortcutCatalog.Find(ShortcutChord.From(Key.F, Platform)));
        Assert.Equal(ShortcutCommand.Blame, ShortcutCatalog.Find(ShortcutChord.From(Key.A, Platform | KeyModifiers.Shift)));
    }

    [Fact]
    public void UnexpectedModifiers_DoNotFormACommandChord()
    {
        Assert.Equal(string.Empty, ShortcutChord.From(Key.T, NonPlatformModifier));
        Assert.Null(ShortcutCatalog.Find(ShortcutChord.From(Key.T, NonPlatformModifier)));
        Assert.Equal("Ctrl+Shift+Alt+L", ShortcutChord.From(Key.L, Platform | KeyModifiers.Shift | KeyModifiers.Alt));
        Assert.Null(ShortcutCatalog.Find(ShortcutChord.From(Key.L, Platform | KeyModifiers.Shift | KeyModifiers.Alt)));
        Assert.Equal(ShortcutCommand.OpenRepository, ShortcutCatalog.Find(ShortcutChord.From(Key.T, Platform | NonPlatformModifier)));
    }
}
