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
        var left = new StackPanel
        {
            Spacing = UiTokens.Space(16),
            Children =
            {
                CreateGroup(ShortcutCatalog.Tabs),
                CreateGroup(ShortcutCatalog.Repository),
                CreateGroup(ShortcutCatalog.Changes),
                CreateGroup(ShortcutCatalog.History),
            },
        };
        var right = new StackPanel
        {
            Spacing = UiTokens.Space(16),
            Children =
            {
                CreateGroup(ShortcutCatalog.View),
                CreateGroup(ShortcutCatalog.Diff),
                CreateGroup(ShortcutCatalog.Blame),
                CreateGroup(ShortcutCatalog.CommandLog),
                CreateGroup(ShortcutCatalog.BrowseFiles),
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

    private static Control CreateGroup(string title)
    {
        var panel = new StackPanel { Spacing = UiTokens.Space(8) };
        var header = new TextBlock { Text = title, Classes = { "caption", "strong" } };
        panel.Children.Add(header);
        var entries = ShortcutCatalog.Entries.Where(entry => entry.Group == title).ToList();
        for (var index = 0; index < entries.Count; index++)
        {
            var row = entries[index];
            if (IsLayout(row))
            {
                var layout = new List<ShortcutCatalog.Entry> { row };
                while (index + 1 < entries.Count && IsLayout(entries[index + 1]))
                {
                    layout.Add(entries[++index]);
                }

                var keys = string.Join(" / ", layout.Select(entry => entry.Keys));
                var actions = string.Join(" / ", layout.Select(entry => entry.Action["Layout: ".Length..]));
                panel.Children.Add(CreateRow(keys, "Layout: " + actions));
                continue;
            }

            panel.Children.Add(CreateRow(row.Alias is null ? row.Keys : $"{row.Keys} / {row.Alias}", row.Action));
        }

        return panel;
    }

    private static bool IsLayout(ShortcutCatalog.Entry entry) =>
        entry.Command is ShortcutCommand.LayoutBottom or ShortcutCommand.LayoutRight or ShortcutCommand.LayoutOff;

    private static Control CreateRow(string keys, string action)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions($"{KeyColumnWidth},*"),
            ColumnSpacing = UiTokens.Space(12),
        };
        grid.Children.Add(CreateShortcutKeys(Shortcuts.Format(keys)));
        var label = new TextBlock
        {
            Text = action,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Classes = { "caption", "text" },
        };
        Grid.SetColumn(label, 1);
        grid.Children.Add(label);
        return grid;
    }

    private static Control CreateShortcutKeys(string shortcut)
    {
        var tokens = shortcut.Split(" / ", StringSplitOptions.RemoveEmptyEntries);
        var panel = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            ItemSpacing = UiTokens.Space(4),
            LineSpacing = UiTokens.Space(4),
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
