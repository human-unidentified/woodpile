using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Model;

namespace Woodpile.App.Views;

public sealed class SnapshotsDialog : DialogBase
{
    public SnapshotsDialog(SnapshotsDialogRequest request)
        : base(
            "Snapshots",
            new DialogSizing(880, 480, 720, 360, DialogResize.Both),
            request.Notice ?? "Copies of your unsaved work. They are only in this repository.")
    {
        var snapshots = request.Snapshots;
        var list = new ListBox
        {
            ItemsSource = snapshots.Select(CreateRow).ToList(),
            Background = Brushes.Transparent,
            Padding = ScrollGutter,
        };
        list.Classes.Add("flat");
        AutomationProperties.SetName(list, "Snapshots");
        var emptyText = new TextBlock
        {
            Text = "No snapshots yet.",
            IsVisible = snapshots.Count == 0,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Classes = { "muted" },
        };
        SetBody(new Grid { Children = { list, emptyText } });

        void CloseWith(SnapshotActionKind kind)
        {
            if (list.SelectedIndex >= 0 && list.SelectedIndex < snapshots.Count)
            {
                Close(new SnapshotsDialogResult(kind, snapshots[list.SelectedIndex]));
            }
        }

        var restore = AddButton("Restore", () => CloseWith(SnapshotActionKind.Restore), DialogButtonKind.Outline);
        var delete = AddDangerButton("Delete", () => CloseWith(SnapshotActionKind.Delete));
        restore.IsEnabled = delete.IsEnabled = false;
        ToolTip.SetShowOnDisabled(restore, true);
        ToolTip.SetTip(restore, request.RestoreBlockedReason);
        WithHint(
            AddButton("Save snapshot now", () => Close(new SnapshotsDialogResult(SnapshotActionKind.Save)), DialogButtonKind.Outline),
            "Saves the staged, unstaged and new files. Your files and the index do not change.");
        AddCancelButton("Close", () => Close(null), isDefault: true);
        var deleteOld = AddFooterLeftButton(
            "Delete old…",
            () => Close(new SnapshotsDialogResult(SnapshotActionKind.DeleteOld)));
        deleteOld.IsEnabled = request.Old.Count > 0;
        ToolTip.SetShowOnDisabled(deleteOld, true);
        ToolTip.SetTip(
            deleteOld,
            request.Old.Count > 0
                ? "Deletes the snapshots over the limits in Settings. You see the list first."
                : "No snapshots are over the limits in Settings.");

        list.SelectionChanged += (_, _) =>
        {
            var hasSelection = list.SelectedIndex >= 0 && list.SelectedIndex < snapshots.Count;
            restore.IsEnabled = hasSelection && request.RestoreBlockedReason is null;
            delete.IsEnabled = hasSelection;
        };
    }

    internal static Grid CreateRow(WorktreeSnapshot snapshot)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("150,120,64,*,150"),
            ColumnSpacing = UiTokens.Space(12),
        };
        var time = SnapshotText.Time(snapshot);
        var kind = SnapshotText.Kind(snapshot);
        var description = SnapshotText.Description(snapshot);
        // The zero-width run has the font of the other columns, so the smaller mono text gets their baseline.
        var zeroWidth = ((char)0x200B).ToString();
        TextBlock[] columns =
        [
            new() { Text = time },
            new() { Text = kind, TextTrimming = TextTrimming.CharacterEllipsis },
            new() { Inlines = [new Run(zeroWidth), new Run(snapshot.ShortSha) { Classes = { "mono", "caption" } }] },
            new() { Text = snapshot.Branch, TextTrimming = TextTrimming.CharacterEllipsis },
            new() { Text = description, TextTrimming = TextTrimming.CharacterEllipsis },
        ];
        for (var i = 0; i < columns.Length; i++)
        {
            Grid.SetColumn(columns[i], i);
            grid.Children.Add(columns[i]);
        }

        var tip = $"{time}  {kind}  {snapshot.ShortSha}\n{snapshot.Branch}\n{description}";
        ToolTip.SetTip(grid, snapshot.SkippedFiles.Count == 0 ? tip : $"{tip}\n\n{SnapshotText.Skipped(snapshot.SkippedFiles)}");
        return grid;
    }
}
