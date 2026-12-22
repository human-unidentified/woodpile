using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Woodpile.App.Themes;

namespace Woodpile.App.Views;

public sealed class KeyboardShortcutsDialog : DialogBase
{
    private const double SingleColumnWidth = 680;
    private const double SingleColumnMargin = 16;
    private const double KeyColumnWidth = 224;

    public KeyboardShortcutsDialog()
        : base("Keyboard shortcuts", new DialogSizing(880, 560, 560, 440, DialogResize.Both))
    {
        var modifier = Shortcuts.Modifier;
        var tabs = new (string Shortcut, string Action)[]
        {
            ($"{modifier}+T", "Open repository"),
            ($"{modifier}+W", "Close tab"),
            ($"{modifier}+Tab", "Next tab"),
            ($"{modifier}+Shift+Tab", "Previous tab"),
            ($"{modifier}+Shift+B", "Switch branch or create a branch"),
            ($"{modifier}+Shift+E", "Browse files of the repository in a new window"),
            ($"{modifier}+Shift+F", "Fetch"),
            ($"{modifier}+Shift+L", "Pull"),
            ($"{modifier}+Shift+P", "Push"),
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
            ($"{modifier}+Shift+S", "Stage all unstaged changes"),
            ($"{modifier}+Shift+M", "Go to the commit message box"),
            ($"{modifier}+D", "Open the selected file in the external diff tool"),
            ("Space", "Stage or unstage selected changes"),
            ("Delete", "Delete or discard the selected change"),
        };
        var view = new (string Shortcut, string Action)[]
        {
            ($"{modifier}+1 / {modifier}+2 / {modifier}+3", "Layout: Bottom / Right / Off"),
            ($"{modifier}+B", "Toggle sidebar pin and auto-hide"),
            ($"{modifier}+Shift+G / {modifier}+Shift+H", "Show Changes / History"),
            ("Esc", "Clear search, close blame or details, or dismiss overlay"),
        };

        var browser = new (string Shortcut, string Action)[]
        {
            ("Up / Down", "Move through the file tree"),
            ("Right / Left", "Expand or collapse a folder; go to the first child or the parent"),
            ("Enter", "Expand or collapse the selected folder"),
            ("F5", "Read the files again"),
            ($"{modifier}+W", "Close the window"),
        };

        var left = new StackPanel
        {
            Spacing = UiTokens.Space(16),
            Children =
            {
                CreateGroup("Tabs", tabs),
                CreateGroup("Changes", changes),
            },
        };
        var right = new StackPanel
        {
            Spacing = UiTokens.Space(16),
            Children =
            {
                CreateGroup("History", history),
                CreateGroup("View", view),
                CreateGroup("Browse files window", browser),
            },
        };
        var columns = new Grid { ColumnSpacing = UiTokens.Space(24), RowSpacing = UiTokens.Space(16) };
        columns.Children.Add(left);
        columns.Children.Add(right);
        var singleColumn = false;
        void Arrange(bool single)
        {
            singleColumn = single;
            columns.ColumnDefinitions = new ColumnDefinitions(single ? "*" : "*,*");
            columns.RowDefinitions = new RowDefinitions(single ? "Auto,Auto" : "Auto");
            Grid.SetColumn(right, single ? 0 : 1);
            Grid.SetRow(right, single ? 1 : 0);
        }

        Arrange(false);
        columns.SizeChanged += (_, e) =>
        {
            var single = singleColumn
                ? e.NewSize.Width < SingleColumnWidth + SingleColumnMargin
                : e.NewSize.Width < SingleColumnWidth;
            if (single != singleColumn)
            {
                Arrange(single);
            }
        };

        SetBody(new ScrollViewer
        {
            Content = columns,
            Padding = ScrollGutter,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        });
        AddCancelButton("Close", () => Close(null), isDefault: true);
    }

    private static Control CreateGroup(string title, IReadOnlyList<(string Shortcut, string Action)> rows)
    {
        var panel = new StackPanel { Spacing = UiTokens.Space(8) };
        var header = new TextBlock { Text = title, Classes = { "caption", "strong" } };
        panel.Children.Add(header);
        foreach (var row in rows)
        {
            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions($"{KeyColumnWidth},*"),
                ColumnSpacing = UiTokens.Space(12),
            };
            grid.Children.Add(CreateShortcutKeys(row.Shortcut));
            var action = new TextBlock
            {
                Text = row.Action,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
                Classes = { "caption", "text" },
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
            Spacing = UiTokens.Space(4),
            VerticalAlignment = VerticalAlignment.Center,
        };
        for (var index = 0; index < tokens.Length; index++)
        {
            if (index > 0)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = "/",
                    VerticalAlignment = VerticalAlignment.Center,
                    Classes = { "muted" },
                });
            }

            panel.Children.Add(new Border
            {
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = tokens[index] },
                Classes = { "keycap" },
            });
        }

        return panel;
    }
}
