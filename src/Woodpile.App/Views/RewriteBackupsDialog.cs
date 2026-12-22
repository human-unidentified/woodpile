using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Woodpile.App.Themes;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;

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
                Close(new RewriteBackupAction(RewriteBackupActionKind.Restore, [backups[list.SelectedIndex]]));
            }
        }, DialogButtonKind.Outline);
        restoreButton.IsEnabled = false;
        var deleteButton = AddDangerButton("Delete", () =>
        {
            if (list.SelectedIndex >= 0 && list.SelectedIndex < backups.Count)
            {
                Close(new RewriteBackupAction(RewriteBackupActionKind.Delete, [backups[list.SelectedIndex]]));
            }
        });
        deleteButton.IsEnabled = false;
        var old = RewriteOps.SelectOldBackups(backups, DateTimeOffset.Now - RewriteOps.OldBackupAge);
        var deleteOldButton = AddFooterLeftButton(
            "Delete old backups…",
            () => Close(new RewriteBackupAction(RewriteBackupActionKind.DeleteOld, old)));
        deleteOldButton.IsEnabled = old.Count > 0;
        ToolTip.SetShowOnDisabled(deleteOldButton, true);
        ToolTip.SetTip(
            deleteOldButton,
            old.Count > 0
                ? old.Count == 1
                    ? "Delete the 1 backup that is older than 30 days. You see it first."
                    : $"Delete the {old.Count} backups that are older than 30 days. You see the list first."
                : "No backups older than 30 days");
        AddCancelButton("Close", () => Close(null), isDefault: true);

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
