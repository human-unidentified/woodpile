using Avalonia;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Woodpile.App.Themes;
using Woodpile.Core.Model;

namespace Woodpile.App.Views;

public sealed class RewriteBackupsDialog : DialogBase
{
    public RewriteBackupsDialog(IReadOnlyList<RewriteBackup> backups)
        : base("Backups", new DialogSizing(880, 480, 640, 360, DialogResize.Both))
    {
        var list = new ListBox
        {
            ItemsSource = backups.Select(CreateRow).ToList(),
            Background = Avalonia.Media.Brushes.Transparent,
            Padding = ScrollGutter,
        };
        list.Classes.Add("flat");
        var emptyText = new TextBlock
        {
            Text = "No history backups found.",
            IsVisible = backups.Count == 0,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ResourceBrush("WpMutedBrush"),
        };

        var listArea = new Grid();
        listArea.Children.Add(list);
        listArea.Children.Add(emptyText);
        SetBody(listArea);

        var restoreButton = AddButton("Restore", () =>
        {
            if (list.SelectedIndex >= 0 && list.SelectedIndex < backups.Count)
            {
                Close(new RewriteBackupAction(backups[list.SelectedIndex], Restore: true));
            }
        }, DialogButtonKind.Outline);
        restoreButton.IsEnabled = false;
        var deleteButton = AddDangerButton("Delete", () =>
        {
            if (list.SelectedIndex >= 0 && list.SelectedIndex < backups.Count)
            {
                Close(new RewriteBackupAction(backups[list.SelectedIndex], Restore: false));
            }
        });
        deleteButton.IsEnabled = false;
        AddPrimaryButton("Close", () => Close(null), isDefault: true, isCancel: true);

        list.SelectionChanged += (_, _) =>
        {
            var hasSelection = list.SelectedIndex >= 0 && list.SelectedIndex < backups.Count;
            restoreButton.IsEnabled = hasSelection;
            deleteButton.IsEnabled = hasSelection;
        };
    }

    private static Control CreateRow(RewriteBackup backup)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("150,180,64,*"),
            ColumnSpacing = UiTokens.Space(12),
        };
        var date = new TextBlock { Text = backup.CreatedAt.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) };
        var branch = new TextBlock { Text = backup.Branch, TextTrimming = TextTrimming.CharacterEllipsis };
        var sha = new TextBlock { Text = backup.ShortSha, Classes = { "mono" } };
        var subject = new TextBlock { Text = backup.Subject, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(branch, 1);
        Grid.SetColumn(sha, 2);
        Grid.SetColumn(subject, 3);
        grid.Children.Add(date);
        grid.Children.Add(branch);
        grid.Children.Add(sha);
        grid.Children.Add(subject);
        ToolTip.SetTip(grid, $"{date.Text}  {backup.Branch}  {backup.ShortSha}\n{backup.Subject}");
        return grid;
    }
}
