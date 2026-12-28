using Avalonia.Controls;

namespace Woodpile.App.Views;

internal sealed class MenuBuilder(MenuFlyout flyout, Func<Func<Task>, string, Task> run)
{
    public void Item(string header, Func<Task> action, bool isEnabled = true, string? disabledTip = null)
    {
        var item = new MenuItem { Header = header, IsEnabled = isEnabled };
        if (!isEnabled && disabledTip is not null)
        {
            ToolTip.SetTip(item, disabledTip);
            ToolTip.SetShowOnDisabled(item, true);
        }

        item.Click += async (_, _) => await run(action, header);
        flyout.Items.Add(item);
    }

    public void Header(string header) =>
        flyout.Items.Add(new MenuItem { Header = header, IsEnabled = false });

    public void Submenu(string header, IEnumerable<MenuItem> items)
    {
        var submenu = new MenuItem { Header = header };
        foreach (var item in items)
        {
            submenu.Items.Add(item);
        }

        flyout.Items.Add(submenu);
    }
}
