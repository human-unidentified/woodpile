using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace Woodpile.App.Controls;

public sealed class ClickThroughToolTip
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<ClickThroughToolTip, Control, bool>("IsEnabled");

    private ClickThroughToolTip()
    {
    }

    static ClickThroughToolTip()
    {
        IsEnabledProperty.Changed.AddClassHandler<Control>((control, change) => OnIsEnabledChanged(control, change));
    }

    public static bool GetIsEnabled(Control control) => control.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(Control control, bool value) => control.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(Control control, AvaloniaPropertyChangedEventArgs change)
    {
        if (!change.GetNewValue<bool>())
        {
            return;
        }

        control.AttachedToVisualTree -= OnToolTipAttached;
        control.AttachedToVisualTree += OnToolTipAttached;
        DisablePopupHitTest(control);
    }

    private static void OnToolTipAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is Control control)
        {
            DisablePopupHitTest(control);
        }
    }

    private static void DisablePopupHitTest(Control control)
    {
        for (var visual = control.GetVisualParent(); visual is not null; visual = visual.GetVisualParent())
        {
            if (visual is PopupRoot or OverlayPopupHost)
            {
                if (visual is InputElement input)
                {
                    input.IsHitTestVisible = false;
                }

                return;
            }
        }
    }
}
