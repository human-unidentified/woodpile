using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.App.Views;

public sealed class RewriteBackupsDialog : DialogBase
{
    public RewriteBackupsDialog(
        IReadOnlyList<RewriteBackup> backups,
        IReadOnlyList<string> localBranches,
        string? operationReason,
        Func<Task<string?>> readOperationReason)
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
            Text = "No backups found.",
            IsVisible = backups.Count == 0,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            [!TextBlock.ForegroundProperty] = new DynamicResourceExtension("WpMutedBrush"),
        };

        var listArea = new Grid();
        listArea.Children.Add(list);
        listArea.Children.Add(emptyText);
        SetBody(listArea);

        var generation = 0;
        async Task ReadReasonAsync()
        {
            var current = ++generation;
            var reason = await readOperationReason();
            // A newer read wins.
            if (current == generation)
            {
                operationReason = reason;
            }
        }

        Button? restoreButton = null;
        void UpdateRestoreButton()
        {
            var blockedReason = list.SelectedIndex >= 0 && list.SelectedIndex < backups.Count
                ? DisabledActionRules.RestoreBackupBlockedReason(backups[list.SelectedIndex], localBranches, operationReason)
                : null;
            restoreButton!.IsEnabled = list.SelectedIndex >= 0 && list.SelectedIndex < backups.Count && blockedReason is null;
            ToolTip.SetTip(restoreButton, blockedReason);
        }

        restoreButton = AddButton("Restore", async () =>
        {
            if (list.SelectedIndex < 0 || list.SelectedIndex >= backups.Count)
            {
                return;
            }

            var selected = backups[list.SelectedIndex];
            // An operation can start or end while this window is open.
            await ReadReasonAsync();
            if (DisabledActionRules.RestoreBackupBlockedReason(selected, localBranches, operationReason) is not null)
            {
                UpdateRestoreButton();
                return;
            }

            Close(new RewriteBackupAction(RewriteBackupActionKind.Restore, [selected]));
        }, DialogButtonKind.Outline);
        restoreButton.IsEnabled = false;
        ToolTip.SetShowOnDisabled(restoreButton, true);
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

        // The user can finish the operation in another program and come back.
        Activated += async (_, _) =>
        {
            await ReadReasonAsync();
            UpdateRestoreButton();
        };

        list.SelectionChanged += (_, _) =>
        {
            var hasSelection = list.SelectedIndex >= 0 && list.SelectedIndex < backups.Count;
            UpdateRestoreButton();
            deleteButton.IsEnabled = hasSelection;
        };
    }

    public static string KindText(RewriteBackup backup) => backup.Kind switch
    {
        BackupKind.Branch => "Branch deleted",
        BackupKind.Stash => "Stash dropped",
        _ => backup.Branch,
    };

    private static Control CreateRow(RewriteBackup backup)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("150,180,64,*"),
            ColumnSpacing = UiTokens.Space(12),
        };
        var date = new TextBlock { Text = backup.CreatedAt.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) };
        var kind = new TextBlock { Text = KindText(backup), TextTrimming = TextTrimming.CharacterEllipsis };
        var sha = new TextBlock { Text = backup.ShortSha, Classes = { "mono" } };
        // The deleted branch is named here, because the second column says what happened to it.
        var description = backup.Kind == BackupKind.Branch ? $"{backup.Branch}: {backup.Subject}" : backup.Subject;
        var subject = new TextBlock { Text = description, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(kind, 1);
        Grid.SetColumn(sha, 2);
        Grid.SetColumn(subject, 3);
        grid.Children.Add(date);
        grid.Children.Add(kind);
        grid.Children.Add(sha);
        grid.Children.Add(subject);
        ToolTip.SetTip(grid, $"{date.Text}  {KindText(backup)}  {backup.ShortSha}\n{description}");
        return grid;
    }
}
