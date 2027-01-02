using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Platform.Logging;

namespace Woodpile.App.ViewModels;

/// <summary>The window that prepares a rebase of several commits. It changes nothing in git.</summary>
public sealed partial class InteractiveRebaseViewModel : ViewModelBase, IDisposable
{
    private readonly RebaseEditor _editor;
    private readonly HashSet<string> _expanded = new(StringComparer.Ordinal);
    private readonly Func<CommitMessageDialogRequest> _createMessageRequest;
    private string? _shownDetails;
    private bool _disposed;

    [ObservableProperty]
    private RebaseListItem? _selectedItem;

    [ObservableProperty]
    private bool _showsFiles = true;

    internal InteractiveRebaseViewModel(
        RepoTabViewModel tab,
        RebaseRange range,
        DiffDisplayViewModel diff,
        SyntaxService syntax,
        IUiDispatcher ui,
        FileLog? fileLog,
        Func<CommitMessageDialogRequest> createMessageRequest)
    {
        _editor = new RebaseEditor(range);
        _createMessageRequest = createMessageRequest;
        Diff = diff;
        BranchName = tab.BranchName;
        var published = range.Commits.Count(commit => commit.IsPublished);
        PublishedWarning = published == 0
            ? null
            : $"{published} of these commits {(published == 1 ? "is" : "are")} already on {(string.IsNullOrEmpty(tab.Upstream) ? "a remote" : tab.Upstream)}. "
                + "If the rebase changes them, you must force push.";
        StagedWarning = tab.StagedChanges.Count == 0
            ? null
            : "You have staged changes. After the rebase they are in your files, but not staged.";
        Details = new CommitDetailsViewModel(
            tab.Session, ui, syntax, fileLog,
            updateSelectedCommitMarks: _ => { },
            cancelEligibility: () => { },
            resetEligibility: () => { },
            startEligibilityCheck: _ => { },
            isOnScreen: () => true,
            filesAsTree: () => tab.FilesAsTree,
            whitespace: () => diff.Whitespace);
        diff.PropertyChanged += OnDiffPropertyChanged;
        Items = CreateItems();
        SelectedItem = Items[0];
    }

    /// <summary>The list has new items. The view shows them and then the selected one.</summary>
    public event Action? ItemsChanged;

    public IReadOnlyList<RebaseListItem> Items { get; private set; }

    public CommitDetailsViewModel Details { get; }

    public DiffDisplayViewModel Diff { get; }

    public string BranchName { get; }

    public string? PublishedWarning { get; }

    public string? StagedWarning { get; }

    public string Warnings => string.Join("\n", new[] { PublishedWarning, StagedWarning }.OfType<string>());

    public bool HasChanges => _editor.HasChanges;

    public string? Error => HasChanges ? _editor.Error : null;

    public string Summary => _editor.Summary;

    public bool CanApply => HasChanges && Error is null;

    public IReadOnlyList<string> DeletedCommits =>
        _editor.DeletedCommits.Select(commit => $"{commit.ShortSha} {commit.Subject}").ToList();

    public bool CanMoveUp => SelectedRow is { } row && _editor.CanMove(row, -1);

    public bool CanMoveDown => SelectedRow is { } row && _editor.CanMove(row, 1);

    public bool CanDelete => SelectedRow is not null;

    public bool CanEditMessage => SelectedRow is { } row && !_editor.Rows[row].IsDeleted;

    public bool CanSquash => SelectedRow is { } row && _editor.SquashBlockedReason(row) is null;

    public string SquashTip =>
        (SelectedRow is { } row ? _editor.SquashBlockedReason(row) : null) ?? "Puts the selected commit into the older commit below it. You can also drag a commit onto another one. Shortcut: S";

    public bool CanTakeOut => SelectedItem is { } item && (item.IsMember || item.IsFolder);

    public string TakeOutText => SelectedItem is { IsFolder: true } ? "Ungroup" : "Take out";

    public bool CanUndo => _editor.CanUndo;

    public string DeleteText => SelectedRow is { } row && _editor.Rows[row].IsDeleted ? "Restore" : "Delete";

    public string SelectedMessage =>
        SelectedItem is not { } item ? string.Empty : item.Member?.Message ?? item.Row.Message;

    public RebasePlan Plan => _editor.ToPlan();

    private int? SelectedRow => SelectedItem is { IsMember: false } item ? item.RowIndex : null;

    public void Move(int offset)
    {
        if (SelectedRow is { } row && _editor.CanMove(row, offset))
        {
            _editor.Move(row, offset);
            ShowItems(row + offset);
        }
    }

    public void Squash()
    {
        if (SelectedRow is { } row && _editor.SquashBlockedReason(row) is null)
        {
            _editor.Squash(row);
            ShowItems(row);
        }
    }

    public void ToggleDeleted()
    {
        if (SelectedRow is { } row)
        {
            _editor.ToggleDeleted(row);
            ShowItems(row);
        }
    }

    public void TakeOut()
    {
        if (SelectedItem is { IsMember: true, Member: { } member } item)
        {
            var wasExpanded = _expanded.Contains(item.Row.Commits[0].Sha);
            var taken = _editor.TakeOut(item.RowIndex, member.Sha);
            // The taken commit is next to what is left of its group.
            KeepExpanded(wasExpanded, taken == item.RowIndex ? item.RowIndex + 1 : item.RowIndex);
            ShowItems(taken);
        }
        else if (SelectedItem is { IsFolder: true } group)
        {
            ShowItems(_editor.Ungroup(group.RowIndex));
        }
    }

    public void Drop(RebaseListItem dragged, RebaseDrop drop)
    {
        // A line of an older list must not change the list that the user sees now.
        if (!Items.Any(item => ReferenceEquals(item, dragged)) || !CanDrop(dragged, drop))
        {
            return;
        }

        var index = dragged.RowIndex;
        var wasExpanded = _expanded.Contains(dragged.Row.Commits[0].Sha);
        int result;
        if (drop.Kind == RebaseDropKind.Into)
        {
            result = dragged.Member is { } member
                ? _editor.SquashMemberInto(index, member.Sha, drop.Index)
                : _editor.SquashInto(index, drop.Index);
            _expanded.Add(_editor.Rows[result].Commits[0].Sha);
            if (dragged.IsMember)
            {
                // What is left of the old group stays in its place.
                KeepExpanded(wasExpanded, index);
            }
        }
        else if (dragged.Member is { } member)
        {
            result = _editor.TakeOutTo(index, member.Sha, drop.Index);
            KeepExpanded(wasExpanded, result <= index ? index + 1 : index);
        }
        else
        {
            result = _editor.MoveTo(index, drop.Index);
        }

        ShowItems(result);
    }

    public void Undo()
    {
        if (_editor.CanUndo)
        {
            var selected = SelectedItem?.RowIndex ?? 0;
            _editor.Undo();
            ShowItems(Math.Min(selected, _editor.Rows.Count - 1));
        }
    }

    public void Reset()
    {
        if (HasChanges)
        {
            _editor.Reset();
            _expanded.Clear();
            ShowItems(0);
        }
    }

    public CommitMessageDialogRequest CreateMessageRequest() =>
        _createMessageRequest() with { InitialMessage = SelectedMessage };

    public void SetMessage(string message)
    {
        if (CanEditMessage && SelectedRow is { } row && RebaseTodoWriter.ValidateMessage(message) is null)
        {
            _editor.SetMessage(row, message);
            ShowItems(row);
        }
    }

    public void SetExpanded(RebaseListItem item, bool expanded)
    {
        var key = item.Row.Commits[0].Sha;
        if (item.Row.IsGroup && (expanded ? _expanded.Add(key) : _expanded.Remove(key)))
        {
            ShowItems(item.RowIndex);
        }
    }

    public void SelectGroup(RebaseListItem member) =>
        SelectedItem = Items.First(item => item.RowIndex == member.RowIndex && !item.IsMember);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Diff.PropertyChanged -= OnDiffPropertyChanged;
        Details.Dispose();
    }

    partial void OnSelectedItemChanged(RebaseListItem? value)
    {
        NotifyState();
        ShowDetails(value);
    }

    private bool CanDrop(RebaseListItem dragged, RebaseDrop drop) =>
        drop.Kind == RebaseDropKind.Into
            ? drop.Index >= 0 && drop.Index < _editor.Rows.Count && drop.Index != dragged.RowIndex
                && !dragged.IsDeleted && !_editor.Rows[drop.Index].IsDeleted
            : drop.Index >= 0 && drop.Index <= _editor.Rows.Count
                && (dragged.IsMember || (drop.Index != dragged.RowIndex && drop.Index != dragged.RowIndex + 1));

    // The key of an open group is its oldest commit, and that commit can leave the group.
    private void KeepExpanded(bool wasExpanded, int row)
    {
        if (wasExpanded && _editor.Rows[row].IsGroup)
        {
            _expanded.Add(_editor.Rows[row].Commits[0].Sha);
        }
    }

    private void ShowItems(int selectedRow)
    {
        Items = CreateItems();
        SelectedItem = Items.First(item => item.RowIndex == selectedRow && !item.IsMember);
        NotifyState();
        ItemsChanged?.Invoke();
    }

    private List<RebaseListItem> CreateItems()
    {
        var now = DateTimeOffset.Now;
        var items = new List<RebaseListItem>();
        for (var i = 0; i < _editor.Rows.Count; i++)
        {
            var row = _editor.Rows[i];
            var isExpanded = row.IsGroup && _expanded.Contains(row.Commits[0].Sha);
            items.Add(new RebaseListItem(i, row, null, isExpanded, now));
            if (isExpanded)
            {
                items.AddRange(row.Commits.Reverse().Select(commit => new RebaseListItem(i, row, commit, false, now)));
            }
        }

        return items;
    }

    private void NotifyState()
    {
        OnPropertyChanged(nameof(HasChanges));
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(CanMoveUp));
        OnPropertyChanged(nameof(CanMoveDown));
        OnPropertyChanged(nameof(CanDelete));
        OnPropertyChanged(nameof(CanEditMessage));
        OnPropertyChanged(nameof(CanSquash));
        OnPropertyChanged(nameof(CanTakeOut));
        OnPropertyChanged(nameof(TakeOutText));
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(SquashTip));
        OnPropertyChanged(nameof(DeleteText));
        OnPropertyChanged(nameof(SelectedMessage));
    }

    private void ShowDetails(RebaseListItem? item)
    {
        if (item is null || _disposed)
        {
            return;
        }

        var isGroup = item.IsFolder;
        var commit = item.Member ?? item.Row.Commits[^1];
        var key = isGroup ? string.Join(' ', item.Row.Commits.Select(member => member.Sha)) : commit.Sha;
        if (key == _shownDetails)
        {
            return;
        }

        _shownDetails = key;
        ShowsFiles = !isGroup || _editor.IsOneDiff(item.Row);
        _ = !ShowsFiles ? Details.ShowSingleCommitAsync(null)
            : isGroup ? Details.ShowCommitComparisonAsync(CreateHistoryRow(item.Row.Commits[0].Parents[0], null), CreateHistoryRow(commit.Sha, commit))
            : Details.ShowSingleCommitAsync(CreateHistoryRow(commit.Sha, commit));
    }

    private static HistoryRow CreateHistoryRow(string sha, RebaseCommit? commit) => new(
        commit?.Subject ?? string.Empty,
        commit?.Author ?? string.Empty,
        commit is null ? string.Empty : RelativeDateFormatter.Format(commit.AuthorDate, DateTimeOffset.Now),
        sha,
        Woodpile.Platform.Text.ShaText.ShortSha(sha),
        Graph: null,
        IsHead: false,
        Labels: [],
        new HistoryColumnWidths(),
        commit?.Parents ?? []);

    private void OnDiffPropertyChanged(object? _, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DiffDisplayViewModel.IgnoreLineEndingChanges)
            or nameof(DiffDisplayViewModel.IgnoreWhitespaceChanges))
        {
            Details.ReloadDiff();
        }
    }
}
