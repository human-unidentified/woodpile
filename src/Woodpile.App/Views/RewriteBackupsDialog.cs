using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Woodpile.Core.Model;

namespace Woodpile.App.Views;

public sealed class RewriteBackupsDialog : Window
{
    public RewriteBackupsDialog(IReadOnlyList<RewriteBackup> backups)
    {
        Title = "History edits";
        Width = 720;
        Height = 420;
        MinWidth = 520;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var entries = backups
            .Select(backup => new BackupEntry(backup, FormatBackup(backup)))
            .ToList();
        var list = new ListBox
        {
            ItemsSource = entries.Select(entry => entry.Display).ToList(),
            Background = Avalonia.Media.Brushes.Transparent,
        };
        var emptyText = new TextBlock
        {
            Text = "No history backups found.",
            IsVisible = backups.Count == 0,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Avalonia.Media.Brushes.Gray,
        };
        var restoreButton = new Button { Content = "Restore", IsEnabled = false, MinWidth = 80 };
        var deleteButton = new Button { Content = "Delete", IsEnabled = false, MinWidth = 80 };
        var closeButton = new Button { Content = "Close", IsCancel = true, IsDefault = true, MinWidth = 80 };

        list.SelectionChanged += (_, _) =>
        {
            var hasSelection = list.SelectedIndex >= 0 && list.SelectedIndex < entries.Count;
            restoreButton.IsEnabled = hasSelection;
            deleteButton.IsEnabled = hasSelection;
        };
        restoreButton.Click += (_, _) =>
        {
            if (list.SelectedIndex >= 0 && list.SelectedIndex < entries.Count)
            {
                Close(new RewriteBackupAction(entries[list.SelectedIndex].Backup, Restore: true));
            }
        };
        deleteButton.Click += (_, _) =>
        {
            if (list.SelectedIndex >= 0 && list.SelectedIndex < entries.Count)
            {
                Close(new RewriteBackupAction(entries[list.SelectedIndex].Backup, Restore: false));
            }
        };
        closeButton.Click += (_, _) => Close(null);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Children = { restoreButton, deleteButton, closeButton },
        };
        var grid = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto"),
            Margin = new Thickness(12),
            RowSpacing = 10,
        };
        var listArea = new Grid();
        listArea.Children.Add(list);
        listArea.Children.Add(emptyText);
        grid.Children.Add(listArea);
        Grid.SetRow(buttons, 1);
        grid.Children.Add(buttons);
        Content = grid;
    }

    private static string FormatBackup(RewriteBackup backup) =>
        $"{backup.CreatedAt.LocalDateTime:yyyy-MM-dd HH:mm:ss}  {backup.Branch}  {backup.ShortSha}  {backup.Subject}";

    private sealed record BackupEntry(RewriteBackup Backup, string Display);
}
