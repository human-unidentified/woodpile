using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Woodpile.App.Controls;

namespace Woodpile.App.Views;

/// <summary>The buttons in the header of a diff, and the keys of these buttons.</summary>
public sealed partial class DiffToolbar : StackPanel
{
    public static readonly StyledProperty<DiffViewControl?> TargetProperty =
        AvaloniaProperty.Register<DiffToolbar, DiffViewControl?>(nameof(Target));

    private TopLevel? _topLevel;

    public DiffToolbar() => InitializeComponent();

    /// <summary>The diff that the arrows move.</summary>
    public DiffViewControl? Target
    {
        get => GetValue(TargetProperty);
        set => SetValue(TargetProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _topLevel = TopLevel.GetTopLevel(this);
        _topLevel?.AddHandler(KeyDownEvent, OnTopLevelKeyDown);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _topLevel?.RemoveHandler(KeyDownEvent, OnTopLevelKeyDown);
        _topLevel = null;
    }

    // The keys work from anywhere in the window. Only the diff that the user sees takes them.
    private void OnTopLevelKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled
            || e.Key != Key.F7
            || e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift)
            || Target is not { IsEffectivelyVisible: true, IsCovered: false } target)
        {
            return;
        }

        e.Handled = true;
        if (e.KeyModifiers == KeyModifiers.Shift)
        {
            target.GoToPreviousChange();
        }
        else
        {
            target.GoToNextChange();
        }
    }

    private void OnPreviousChangeClick(object? sender, RoutedEventArgs e)
    {
        var hadFocus = PreviousChangeButton.IsFocused;
        Target?.GoToPreviousChange();
        KeepFocus(hadFocus, PreviousChangeButton, NextChangeButton);
    }

    private void OnNextChangeClick(object? sender, RoutedEventArgs e)
    {
        var hadFocus = NextChangeButton.IsFocused;
        Target?.GoToNextChange();
        KeepFocus(hadFocus, NextChangeButton, PreviousChangeButton);
    }

    // At an end the used button turns off, and the focus would be lost.
    private static void KeepFocus(bool hadFocus, Button used, Button other)
    {
        if (hadFocus && !used.IsEnabled)
        {
            other.Focus(NavigationMethod.Tab);
        }
    }

    private void OnOptionsOpened(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(
            () => IgnoreLineEndingsOption.Focus(NavigationMethod.Tab),
            DispatcherPriority.Loaded);
}
