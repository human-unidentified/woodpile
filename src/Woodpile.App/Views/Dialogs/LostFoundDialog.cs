using System.Globalization;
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

public sealed class LostFoundDialog : DialogBase
{
    private const string CommitsSection = "Lost commits";
    private const string StashesSection = "Lost stashes";
    private const string BackupsSection = "Backups";
    private const string SnapshotsSection = "Snapshots";

    private readonly LostFoundDialogRequest _request;
    private readonly ListBox _list = new() { Background = Brushes.Transparent, Padding = ScrollGutter };
    private readonly TextBlock _emptyText = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
        Classes = { "muted" },
    };

    private readonly TextBlock _hint;
    private readonly Button _restore;
    private readonly Button _delete;
    private string _section = CommitsSection;
    private IReadOnlyList<object> _items = [];
    private LostFoundList? _lost;
    private bool _isReading = true;

    public LostFoundDialog(LostFoundDialogRequest request)
        : base("Lost & found", new DialogSizing(880, 480, 720, 360, DialogResize.Both))
    {
        _request = request;
        _list.Classes.Add("flat");
        _list.ContainerPrepared += (_, e) =>
            AutomationProperties.SetName(e.Container, _list.Items[e.Index] is Control row ? ToolTip.GetTip(row) as string : null);
        _hint = Hint(string.Empty);
        SetBody(FormRows(
            2,
            Segmented([CommitsSection, StashesSection, BackupsSection, SnapshotsSection], _section, ShowSection),
            _hint,
            new Grid { Children = { _list, _emptyText } }));

        _restore = AddButton("Restore", Restore, DialogButtonKind.Outline);
        ToolTip.SetShowOnDisabled(_restore, true);
        _delete = AddDangerButton("Delete", Delete);
        AddCancelButton("Close", () => Close(null), isDefault: true);
        _list.SelectionChanged += (_, _) => UpdateButtons();
        ShowSection(_section);
        var closing = new CancellationTokenSource();
        Closed += (_, _) =>
        {
            closing.Cancel();
            closing.Dispose();
        };
        _ = ReadLostAsync(closing.Token);
    }

    private object? Selected => _list.SelectedIndex >= 0 && _list.SelectedIndex < _items.Count ? _items[_list.SelectedIndex] : null;

    private async Task ReadLostAsync(CancellationToken cancellationToken)
    {
        try
        {
            _lost = await _request.ReadLostAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        _isReading = false;
        if (_section is CommitsSection or StashesSection)
        {
            ShowSection(_section);
        }
    }

    private void ShowSection(string section)
    {
        _section = section;
        IReadOnlyList<object>? items;
        List<Control> rows;
        switch (section)
        {
            case BackupsSection:
                items = _request.Backups;
                rows = (_request.Backups ?? []).Select(RewriteBackupsDialog.CreateRow).ToList();
                break;
            case SnapshotsSection:
                items = _request.Snapshots;
                rows = (_request.Snapshots ?? []).Select(SnapshotsDialog.CreateRow).ToList<Control>();
                break;
            default:
                var commits = section == StashesSection ? _lost?.Stashes : _lost?.Commits;
                items = commits;
                rows = (commits ?? []).Select(CreateRow).ToList<Control>();
                break;
        }

        _items = items ?? [];
        _list.ItemsSource = rows;
        AutomationProperties.SetName(_list, section);
        _hint.Text = HintText();
        var isLost = section is CommitsSection or StashesSection;
        _emptyText.IsVisible = _items.Count == 0;
        _emptyText.Text = isLost && _isReading ? "Searching the repository…"
            : items is null ? UiErrors.Message($"Could not read the {section.ToLowerInvariant()}.")
            : $"No {section.ToLowerInvariant()} found.";
        _restore.Content = section switch
        {
            CommitsSection => "Restore as branch…",
            StashesSection => "Restore as stash…",
            _ => "Restore",
        };
        _delete.IsVisible = !isLost;
        UpdateButtons();
    }

    private string HintText()
    {
        var text = _section switch
        {
            CommitsSection => "Commits that no branch, tag, stash or backup keeps. Git can delete them in a later cleanup.",
            StashesSection => "Stashes that are not in the stash list any more. Git can delete them in a later cleanup.",
            BackupsSection => "Woodpile makes a backup before an action that can lose commits or edits.",
            _ => "Copies of your unsaved work. They are only in this repository.",
        };
        if (_lost is null || _section is BackupsSection or SnapshotsSection)
        {
            return text;
        }

        var count = _section == StashesSection ? _lost.StashCount : _lost.CommitCount;
        if (count > _items.Count)
        {
            text += $" The list shows the newest {_items.Count} of {count}.";
        }

        return _lost.IsIncomplete ? text + " Git found problems in this repository, so the list can be wrong." : text;
    }

    private void UpdateButtons()
    {
        var blocked = Selected switch
        {
            RewriteBackup backup => DisabledActionRules.RestoreBackupBlockedReason(backup, _request.LocalBranches, _request.RestoreBlockedReason),
            WorktreeSnapshot => _request.RestoreBlockedReason,
            _ => null,
        };
        _restore.IsEnabled = Selected is not null && blocked is null;
        ToolTip.SetTip(_restore, Selected is null ? "Select a row first." : blocked);
        _delete.IsEnabled = Selected is not null;
    }

    private void Restore()
    {
        switch (Selected)
        {
            case RewriteBackup backup:
                Close(new LostFoundDialogResult(Backup: new RewriteBackupsDialogResult(RewriteBackupActionKind.Restore, [backup])));
                break;
            case WorktreeSnapshot snapshot:
                Close(new LostFoundDialogResult(Snapshot: new SnapshotsDialogResult(SnapshotActionKind.Restore, snapshot)));
                break;
            case LostCommit commit:
                Close(new LostFoundDialogResult(Lost: commit));
                break;
        }
    }

    private void Delete()
    {
        switch (Selected)
        {
            case RewriteBackup backup:
                Close(new LostFoundDialogResult(Backup: new RewriteBackupsDialogResult(RewriteBackupActionKind.Delete, [backup])));
                break;
            case WorktreeSnapshot snapshot:
                Close(new LostFoundDialogResult(Snapshot: new SnapshotsDialogResult(SnapshotActionKind.Delete, snapshot)));
                break;
        }
    }

    private static Grid CreateRow(LostCommit commit)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("150,64,3*,2*"),
            ColumnSpacing = UiTokens.Space(12),
        };
        var time = commit.CreatedAt.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        // The zero-width run has the font of the other columns, so the smaller mono text gets their baseline.
        var zeroWidth = ((char)0x200B).ToString();
        TextBlock[] columns =
        [
            new() { Text = time },
            new() { Inlines = [new Run(zeroWidth), new Run(commit.ShortSha) { Classes = { "mono", "caption" } }] },
            new() { Text = commit.Subject, TextTrimming = TextTrimming.CharacterEllipsis },
            new() { Text = commit.Source, TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "muted" } },
        ];
        for (var i = 0; i < columns.Length; i++)
        {
            Grid.SetColumn(columns[i], i);
            grid.Children.Add(columns[i]);
        }

        var kind = commit.IsStash ? "stash" : commit.ParentCount > 1 ? "merge commit" : "commit";
        var tip = $"{time}  {kind}\n{commit.Sha}\n{commit.Subject}";
        ToolTip.SetTip(grid, commit.Source is null ? tip : $"{tip}\n\n{commit.Source}");
        return grid;
    }
}
