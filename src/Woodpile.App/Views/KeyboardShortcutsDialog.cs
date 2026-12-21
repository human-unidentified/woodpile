using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Woodpile.App.Views;

public sealed class KeyboardShortcutsDialog : DialogBase
{
    public KeyboardShortcutsDialog()
        : base("Keyboard shortcuts", DialogSize.Large)
    {
        Height = 520;

        var modifier = Shortcuts.Modifier;
        var tabs = new (string Shortcut, string Action)[]
        {
            ($"{modifier}+T", "Open repository"),
            ($"{modifier}+W", "Close tab"),
            ($"{modifier}+Tab", "Next tab"),
            ($"{modifier}+Shift+Tab", "Previous tab"),
            ($"{modifier}+Shift+B", "Switch branch or create a branch"),
        };
        var history = new (string Shortcut, string Action)[]
        {
            ($"{modifier}+F", "Search history"),
            ($"{modifier}+Shift+A", "Blame the selected file"),
            ("F5", "Refresh repository"),
            ("Enter", "Open commit details in Off layout; activate a sidebar item"),
            ("Space", "Select the focused history commit"),
            ("Up / Down", "Move through sidebar lists"),
        };
        var changes = new (string Shortcut, string Action)[]
        {
            ($"{modifier}+Enter", "Commit changes from the commit message box"),
            ("Space", "Stage or unstage selected changes"),
            ("Delete", "Delete or discard the selected change"),
        };
        var view = new (string Shortcut, string Action)[]
        {
            ($"{modifier}+1 / {modifier}+2 / {modifier}+3", "Layout: Bottom / Right / Off"),
            ($"{modifier}+B", "Toggle sidebar pin and auto-hide"),
            ("Esc", "Clear search, close blame or details, or dismiss overlay"),
        };

        var left = new StackPanel
        {
            Spacing = 18,
            Children =
            {
                CreateGroup("Tabs", tabs),
                CreateGroup("Changes", changes),
            },
        };
        var right = new StackPanel
        {
            Spacing = 18,
            Children =
            {
                CreateGroup("History", history),
                CreateGroup("View", view),
            },
        };
        var columns = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            ColumnSpacing = 24,
        };
        columns.Children.Add(left);
        Grid.SetColumn(right, 1);
        columns.Children.Add(right);

        SetBody(new ScrollViewer
        {
            Content = columns,
            Padding = ScrollGutter,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        });
        AddPrimaryButton("Close", () => Close(null), isDefault: true, isCancel: true);
    }

    private static Control CreateGroup(string title, IReadOnlyList<(string Shortcut, string Action)> rows)
    {
        var panel = new StackPanel { Spacing = 8 };
        var header = new TextBlock { Text = title };
        header.Classes.Add("sh");
        panel.Children.Add(header);
        foreach (var row in rows)
        {
            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                ColumnSpacing = 12,
            };
            grid.Children.Add(CreateShortcutKeys(row.Shortcut));
            var action = new TextBlock
            {
                Text = row.Action,
                FontSize = ResourceDouble("UiFont12", 12),
                Foreground = ResourceBrush("WpTextBrush"),
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(action, 1);
            grid.Children.Add(action);
            panel.Children.Add(grid);
        }

        return panel;
    }

    private static Control CreateShortcutKeys(string shortcut)
    {
        var tokens = shortcut.Split(" / ", StringSplitOptions.RemoveEmptyEntries);
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
        };
        for (var index = 0; index < tokens.Length; index++)
        {
            if (index > 0)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = "/",
                    Foreground = ResourceBrush("WpMutedBrush"),
                    VerticalAlignment = VerticalAlignment.Center,
                });
            }

            panel.Children.Add(new Border
            {
                BorderBrush = ResourceBrush("WpBorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Background = ResourceBrush("WpPaneBrush"),
                Padding = new Thickness(4, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = tokens[index],
                    FontFamily = Mono,
                    FontSize = ResourceDouble("UiFont12", 12),
                    Foreground = ResourceBrush("WpTextBrush"),
                },
            });
        }

        return panel;
    }
}
