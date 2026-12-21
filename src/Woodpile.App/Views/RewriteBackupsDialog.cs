using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Woodpile.Core.Model;

namespace Woodpile.App.Views;

public sealed class RewriteBackupsDialog : DialogBase
{
    public RewriteBackupsDialog(IReadOnlyList<RewriteBackup> backups)
        : base("Backups", DialogSize.Large)
    {
        Height = 420;
        MinHeight = 420;

        var entries = backups
            .Select(backup => new BackupEntry(backup, FormatBackup(backup)))
            .ToList();
        var list = new ListBox
        {
            ItemsSource = entries.Select(entry => entry.Display).ToList(),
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
            if (list.SelectedIndex >= 0 && list.SelectedIndex < entries.Count)
            {
                Close(new RewriteBackupAction(entries[list.SelectedIndex].Backup, Restore: true));
            }
        }, DialogButtonKind.Outline);
        restoreButton.IsEnabled = false;
        var deleteButton = AddDangerButton("Delete", () =>
        {
            if (list.SelectedIndex >= 0 && list.SelectedIndex < entries.Count)
            {
                Close(new RewriteBackupAction(entries[list.SelectedIndex].Backup, Restore: false));
            }
        });
        deleteButton.IsEnabled = false;
        AddPrimaryButton("Close", () => Close(null), isDefault: true, isCancel: true);

        list.SelectionChanged += (_, _) =>
        {
            var hasSelection = list.SelectedIndex >= 0 && list.SelectedIndex < entries.Count;
            restoreButton.IsEnabled = hasSelection;
            deleteButton.IsEnabled = hasSelection;
        };
    }

    private static string FormatBackup(RewriteBackup backup) =>
        $"{backup.CreatedAt.LocalDateTime:yyyy-MM-dd HH:mm:ss}  {backup.Branch}  {backup.ShortSha}  {backup.Subject}";

    private sealed record BackupEntry(RewriteBackup Backup, string Display);
}
