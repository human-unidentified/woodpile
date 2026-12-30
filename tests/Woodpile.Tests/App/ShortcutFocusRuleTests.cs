using Avalonia.Input;
using Woodpile.App;

namespace Woodpile.Tests.App;

public sealed class ShortcutFocusRuleTests
{
    [Theory]
    [InlineData(Key.Escape)]
    [InlineData(Key.Enter)]
    public void UnmodifiedWindowKey_InTextInput_IsSkipped(Key key) =>
        Assert.True(ShortcutFocusRule.ShouldSkip(key, KeyModifiers.None, focusIsTextInput: true));

    [Theory]
    [InlineData(Key.Escape)]
    [InlineData(Key.Enter)]
    public void UnmodifiedWindowKey_OutsideTextInput_IsNotSkipped(Key key) =>
        Assert.False(ShortcutFocusRule.ShouldSkip(key, KeyModifiers.None, focusIsTextInput: false));

    [Theory]
    [InlineData(Key.B)]
    [InlineData(Key.D)]
    [InlineData(Key.D1)]
    [InlineData(Key.D2)]
    [InlineData(Key.D3)]
    public void ModifiedShortcut_StaysGlobal(Key key)
    {
        var modifiers = Shortcuts.PlatformModifier;

        Assert.False(ShortcutFocusRule.ShouldSkip(key, modifiers, focusIsTextInput: true));
        Assert.False(ShortcutFocusRule.ShouldSkip(key, modifiers, focusIsTextInput: false));
    }

    [Theory]
    [InlineData(Key.Escape)]
    [InlineData(Key.Enter)]
    public void ModifiedWindowKey_InTextInput_IsNotSkipped(Key key) =>
        Assert.False(ShortcutFocusRule.ShouldSkip(key, Shortcuts.PlatformModifier, focusIsTextInput: true));

    [Theory]
    [InlineData(Key.Tab)]
    [InlineData(Key.F3)]
    [InlineData(Key.A)]
    public void OtherUnmodifiedKeys_InTextInput_AreNotSkipped(Key key) =>
        Assert.False(ShortcutFocusRule.ShouldSkip(key, KeyModifiers.None, focusIsTextInput: true));

    [Theory]
    [InlineData(Key.Enter)]
    [InlineData(Key.Escape)]
    public void ShiftWindowKey_InTextInput_IsNotSkipped(Key key) =>
        Assert.False(ShortcutFocusRule.ShouldSkip(key, KeyModifiers.Shift, focusIsTextInput: true));
}
