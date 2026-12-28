using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed partial class OverflowToolbar
{
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (More.Flyout is not null)
        {
            return;
        }

        // The flyout presenter takes its items source before Opening and keeps it across opens.
        var items = new AvaloniaList<Control>();
        var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight, ItemsSource = items };
        flyout.Opening += (_, _) => items.AddRange(CreateOverflowItems(flyout));
        flyout.Closed += (_, _) =>
        {
            items.Clear();
            More.Focus();
        };
        More.Flyout = flyout;
    }

    private List<Control> CreateOverflowItems(MenuFlyout flyout)
    {
        var actions = HiddenRepositoryActions.Select(button => CreateOverflowItem(flyout, button)).ToList<Control>();
        var tools = HiddenTools.Select(button => CreateOverflowItem(flyout, button)).ToList();
        if (actions.Count > 0 && tools.Count > 0)
        {
            actions.Add(new Separator());
        }

        actions.AddRange(tools);
        return actions;
    }

    private MenuItem CreateOverflowItem(MenuFlyout flyout, ToolbarButton button)
    {
        var item = new MenuItem
        {
            Header = button.Label,
            Icon = new StrokeIcon { Data = button.Icon },
            InputGesture = button.OverflowGesture,
        };
        var enabledBinding = item.Bind(IsEnabledProperty, button.GetObservable(IsEffectivelyEnabledProperty));
        item.DetachedFromVisualTree += (_, _) => enabledBinding.Dispose();
        var tip = ToolTip.GetTip(button);
        if (!button.IsEffectivelyEnabled && DataContext is MainWindowViewModel viewModel)
        {
            if (viewModel.ActiveTab is null)
            {
                tip = $"Open a repository to use this action. {tip}";
            }
            else if (!viewModel.CanRunCommands)
            {
                tip = $"Wait for the current operation to finish. {tip}";
            }
        }

        ToolTip.SetTip(item, tip);
        ToolTip.SetShowOnDisabled(item, true);
        item.Click += (_, _) =>
        {
            flyout.Hide();
            if (button.IsEffectivelyEnabled)
            {
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
        };
        return item;
    }
}
