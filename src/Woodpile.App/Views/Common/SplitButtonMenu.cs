using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace Woodpile.App.Views;

internal static class SplitButtonMenu
{
    /// <summary>Makes a button and its menu arrow, siblings in one panel, act as one control.</summary>
    public static void Attach(Button main, Button arrow)
    {
        var flyout = (MenuFlyout)arrow.Flyout!;
        flyout.Placement = PlacementMode.Custom;
        flyout.CustomPopupPlacementCallback = placement =>
        {
            // Layout bounds, because a pressed button is drawn scaled down.
            var origin = arrow.GetVisualParent()!.TranslatePoint(default, TopLevel.GetTopLevel(arrow)!) ?? default;
            placement.AnchorRectangle = new Rect(
                origin.X + main.Bounds.X,
                origin.Y + arrow.Bounds.Y,
                arrow.Bounds.Right - main.Bounds.X,
                arrow.Bounds.Height);
            placement.Anchor = PopupAnchor.BottomLeft;
            placement.Gravity = PopupGravity.BottomRight;
        };

        main.Classes.Add("splitMain");
        arrow.Classes.Add("splitArrow");
        void Highlight()
        {
            var active = flyout.IsOpen || main.IsPointerOver || arrow.IsPointerOver || main.IsPressed || arrow.IsPressed;
            main.Classes.Set("splitActive", active);
            arrow.Classes.Set("splitActive", active);
        }

        foreach (var button in new[] { main, arrow })
        {
            button.PropertyChanged += (_, e) =>
            {
                if (e.Property == InputElement.IsPointerOverProperty || e.Property == Button.IsPressedProperty)
                {
                    Highlight();
                }
            };
        }

        flyout.Opened += (_, _) => Highlight();
        flyout.Closed += (_, _) => Highlight();
    }
}
