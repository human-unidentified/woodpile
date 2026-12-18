using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Woodpile.App.Views;

public sealed class KeyboardShortcutsDialog : DialogBase
{
    public KeyboardShortcutsDialog()
        : base("Keyboard shortcuts")
    {
        Width = 600;
        Height = 540;
        MinWidth = 480;
        MinHeight = 360;

        var modifier = Shortcuts.Modifier;
        var rows = new (string Shortcut, string Action)[]
        {
            ($"{modifier}+T", "Open repository"),
            ($"{modifier}+W", "Close tab"),
            ($"{modifier}+Tab", "Next tab"),
            ($"{modifier}+Shift+Tab", "Previous tab"),
            ("F5", "Refresh repository"),
            ($"{modifier}+F", "Search history"),
            ("Esc", "Clear search, close details, or dismiss overlay"),
            ($"{modifier}+Enter", "Commit changes from the commit message box"),
            ($"{modifier}+1 / {modifier}+2 / {modifier}+3", "Layout: Bottom / Right / Off"),
            ($"{modifier}+B", "Toggle sidebar pin and auto-hide"),
            ($"{modifier}+Shift+B", "Switch branch or create a branch"),
            ("Enter", "Open commit details in Off layout; activate a sidebar item"),
            ("Space", "Select the focused history commit; stage or unstage selected changes"),
            ("Delete", "Delete or discard the selected change"),
            ("Up / Down", "Move through sidebar lists"),
        };

        var panel = new StackPanel();
        AddRow(panel, "Shortcut", "Action", header: true);
        foreach (var row in rows)
        {
            AddRow(panel, row.Shortcut, row.Action, header: false);
        }

        SetBody(new ScrollViewer
        {
            Content = panel,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        });
        AddPrimaryButton("Close", () => Close(null), isDefault: true, isCancel: true);
    }

    private static void AddRow(StackPanel panel, string shortcut, string action, bool header)
    {
        var textBrush = header ? ResourceBrush("WpMutedBrush") : ResourceBrush("WpTextBrush");
        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("210,*"),
        };

        var shortcutBlock = new TextBlock
        {
            Text = shortcut,
            FontSize = ResourceDouble("UiFont12", 12),
            FontWeight = header ? FontWeight.SemiBold : FontWeight.Normal,
            Foreground = textBrush,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (!header)
        {
            shortcutBlock.Classes.Add("mono");
        }

        var actionBlock = new TextBlock
        {
            Text = action,
            FontSize = ResourceDouble("UiFont12", 12),
            FontWeight = header ? FontWeight.SemiBold : FontWeight.Normal,
            Foreground = textBrush,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(actionBlock, 1);

        row.Children.Add(shortcutBlock);
        row.Children.Add(actionBlock);
        panel.Children.Add(new Border
        {
            BorderBrush = ResourceBrush("WpBorderBrush"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 4, 0, 6),
            Child = row,
        });
    }
}
