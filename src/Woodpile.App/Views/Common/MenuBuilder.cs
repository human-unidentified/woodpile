using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Woodpile.App.Views;

internal sealed class MenuBuilder(MenuFlyout flyout, Func<Func<Task>, string, Task> run)
{
    public MenuItem Item(
        string header,
        Func<Task> action,
        bool isEnabled = true,
        string? disabledTip = null,
        string? title = null,
        KeyGesture? gesture = null,
        IBrush? foreground = null,
        bool isDefault = false)
    {
        var item = CreateItem(header, action, isEnabled, disabledTip, title, gesture, foreground);
        flyout.Items.Add(item);
        SetDefault(item, isDefault);
        return item;
    }

    /// <summary>A menu header reads one underscore as the mark of an access key, so a Git name needs two.</summary>
    internal static string Literal(string name) => name.Replace("_", "__", StringComparison.Ordinal);

    internal static void SetDefault(MenuItem item, bool isDefault) =>
        item.Classes.Set("defaultAction", isDefault && item.IsEnabled);

    public MenuItem ChildItem(
        MenuItem parent,
        string header,
        Func<Task> action,
        bool isEnabled = true,
        string? title = null,
        string? disabledTip = null,
        IBrush? foreground = null)
    {
        var item = CreateItem(header, action, isEnabled, disabledTip, title, gesture: null, foreground);
        parent.Items.Add(item);
        return item;
    }

    public void Header(string header) =>
        flyout.Items.Add(new MenuItem { Header = header, IsEnabled = false });

    public void Header(Control header) =>
        flyout.Items.Add(new MenuItem { Header = header, IsEnabled = false });

    public void Separator() => flyout.Items.Add(new Separator());

    public void ChildSeparator(MenuItem parent) => parent.Items.Add(new Separator());

    public MenuItem Submenu(string header, bool isEnabled = true)
    {
        var submenu = new MenuItem { Header = header, IsEnabled = isEnabled };
        flyout.Items.Add(submenu);
        return submenu;
    }

    public void Submenu(string header, IEnumerable<MenuItem> items)
    {
        var submenu = Submenu(header);
        foreach (var item in items)
        {
            submenu.Items.Add(item);
        }
    }

    private MenuItem CreateItem(
        string header,
        Func<Task> action,
        bool isEnabled,
        string? disabledTip,
        string? title,
        KeyGesture? gesture,
        IBrush? foreground)
    {
        var item = new MenuItem { Header = header, IsEnabled = isEnabled };
        if (foreground is not null)
        {
            item.Foreground = foreground;
        }

        if (gesture is not null)
        {
            item.InputGesture = gesture;
        }

        if (!isEnabled && disabledTip is not null)
        {
            ToolTip.SetTip(item, disabledTip);
            ToolTip.SetShowOnDisabled(item, true);
        }

        item.Click += async (_, _) => await run(action, title ?? header.TrimEnd('…'));
        return item;
    }
}
