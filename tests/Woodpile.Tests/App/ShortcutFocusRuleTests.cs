using Avalonia.Input;
using Woodpile.App;

namespace Woodpile.Tests.App;

public sealed class ShortcutFocusRuleTests
{
    [Theory]
    [InlineData(Key.Escape)]
    [InlineData(Key.Enter)]
    public void UnmodifiedProgressKey_InTextInput_IsSkipped(Key key) =>
        Assert.True(ShortcutFocusRule.ShouldSkip(key, KeyModifiers.None, focusIsTextInput: true));

    [Theory]
    [InlineData(Key.Escape)]
    [InlineData(Key.Enter)]
    public void UnmodifiedProgressKey_OutsideTextInput_IsNotSkipped(Key key) =>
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
    public void ModifiedProgressKey_InTextInput_IsNotSkipped(Key key) =>
        Assert.False(ShortcutFocusRule.ShouldSkip(key, Shortcuts.PlatformModifier, focusIsTextInput: true));
}
