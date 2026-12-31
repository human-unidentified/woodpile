using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace Woodpile.App.Controls;

/// <summary>A list of button rows that builds only the rows near the view. It is one entry for Tab and the arrows.</summary>
public sealed class VirtualRowsControl : ItemsControl
{
    public VirtualRowsControl()
    {
        ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel());
        // Tab then leaves from the first and last row; the built rows are not in item order.
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Once);
    }

    protected override Type StyleKeyOverride => typeof(ItemsControl);

    public int IndexOfRow(Control row) => Items.IndexOf(row.DataContext);

    public void FocusRow(int index)
    {
        ScrollIntoView(index);
        UpdateLayout();
        if (ContainerFromIndex(index)?.GetVisualDescendants().OfType<Button>().FirstOrDefault() is { } row)
        {
            row.Focus(NavigationMethod.Directional);
            row.BringIntoView();
        }
    }

    // The next row may not be built yet.
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Tab && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift && e.Source is Button row)
        {
            var next = IndexOfRow(row) + (e.KeyModifiers == KeyModifiers.Shift ? -1 : 1);
            if (next >= 0 && next < ItemCount)
            {
                e.Handled = true;
                FocusRow(next);
            }
        }

        base.OnKeyDown(e);
    }

    // Tab enters at the first or last built row, which is not always the first or last row.
    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        if (e.NavigationMethod == NavigationMethod.Tab
            && !(e.OldFocusedElement is Control old && this.IsVisualAncestorOf(old)))
        {
            FocusRow(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? ItemCount - 1 : 0);
        }
    }

    // The remembered row can be recycled, and then Tab skips the whole list.
    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        if (!IsKeyboardFocusWithin)
        {
            KeyboardNavigation.SetTabOnceActiveElement(this, null);
        }
    }
}
