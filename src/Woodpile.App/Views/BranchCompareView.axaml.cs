using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed partial class BranchCompareView : UserControl
{
    private BranchCompareViewModel? _viewModel;
    private bool _syncingCommits;
    private bool _firstFocusGiven;

    public BranchCompareView()
    {
        InitializeComponent();
        CurrentCommitsList.AddHandler(KeyDownEvent, OnCommitKeyDown, RoutingStrategies.Tunnel);
        SelectedCommitsList.AddHandler(KeyDownEvent, OnCommitKeyDown, RoutingStrategies.Tunnel);
        FilesList.AddHandler(KeyDownEvent, OnFilesKeyDown, RoutingStrategies.Tunnel);
        FilesList.AddHandler(Button.ClickEvent, OnFolderChevronClick);
        DataContextChanged += OnDataContextChanged;
    }

    public Control InitialFocusTarget => CurrentCommitsList;

    public void Detach()
    {
        if (_viewModel is { } viewModel)
        {
            viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel = null;
        }

        _firstFocusGiven = false;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        Detach();
        _viewModel = DataContext as BranchCompareViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(BranchCompareViewModel.CurrentCommits)
            or nameof(BranchCompareViewModel.SelectedCommits))
        {
            FocusFirstCommit();
        }
    }

    private void FocusFirstCommit()
    {
        if (_viewModel is not { } viewModel || _firstFocusGiven || viewModel.IsLoading)
        {
            return;
        }

        var list = viewModel.CurrentCommits.Count > 0
            ? CurrentCommitsList
            : viewModel.SelectedCommits.Count > 0
                ? SelectedCommitsList
                : null;
        if (list is null)
        {
            return;
        }

        _firstFocusGiven = true;
        Dispatcher.UIThread.Post(() =>
        {
            if (!ReferenceEquals(_viewModel, viewModel) || !FocusIsOnInitialList())
            {
                return;
            }

            list.UpdateLayout();
            if (list.ItemCount > 0 && list.SelectedIndex < 0)
            {
                _syncingCommits = true;
                try
                {
                    list.SelectedIndex = 0;
                }
                finally
                {
                    _syncingCommits = false;
                }
            }

            if (list.SelectedIndex >= 0 && list.ContainerFromIndex(list.SelectedIndex) is Control container)
            {
                container.Focus(NavigationMethod.Tab);
            }
            else
            {
                list.Focus();
            }
        });
    }

    private bool FocusIsOnInitialList()
    {
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        if (focused is null)
        {
            return true;
        }

        for (var current = focused as Visual; current is not null; current = current.GetVisualParent())
        {
            if (ReferenceEquals(current, CurrentCommitsList))
            {
                return true;
            }
        }

        return false;
    }

    private void OnCommitSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingCommits || sender is not ListBox list || list.SelectedItem is not BranchCompareCommitItem commit)
        {
            return;
        }

        _syncingCommits = true;
        try
        {
            var other = ReferenceEquals(list, CurrentCommitsList) ? SelectedCommitsList : CurrentCommitsList;
            if (other.SelectedItem is not null)
            {
                other.SelectedIndex = -1;
            }
        }
        finally
        {
            _syncingCommits = false;
        }

        _viewModel?.PreviewCommit(commit);
    }

    private void OnCommitTapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is BranchCompareCommitItem commit)
        {
            e.Handled = true;
            _viewModel?.PreviewCommit(commit);
        }
    }

    private void OnCommitDoubleTapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is BranchCompareCommitItem commit)
        {
            e.Handled = true;
            _viewModel?.ActivateCommit(commit);
        }
    }

    private void OnCommitContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not ListBox list
            || (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not { } container
            || container.DataContext is not BranchCompareCommitItem commit)
        {
            return;
        }

        e.Handled = true;
        if (!ReferenceEquals(list.SelectedItem, commit))
        {
            list.SelectedItem = commit;
            _viewModel?.PreviewCommit(commit);
        }

        ShowCommitMenu(container, commit, showAtPointer: true);
    }

    private void ShowCommitMenu(Control anchor, BranchCompareCommitItem commit, bool showAtPointer)
    {
        if (_viewModel is not { } viewModel)
        {
            return;
        }

        var flyout = new MenuFlyout();
        var menu = new MenuBuilder(flyout, RunMenuAsync);
        menu.Item("Open in History", () =>
        {
            viewModel.ActivateCommit(commit);
            return Task.CompletedTask;
        }, isDefault: true);
        menu.Item("Copy SHA", () => CopyShaAsync(commit.Sha));
        if (viewModel.IsPreviewingCommit)
        {
            menu.Item("Show branch changes", () =>
            {
                viewModel.ShowBranchChanges();
                return Task.CompletedTask;
            });
        }

        flyout.ShowAt(anchor, showAtPointer: showAtPointer);
    }

    private async Task RunMenuAsync(Func<Task> action, string what)
    {
        if (TopLevel.GetTopLevel(this) is Window owner)
        {
            await UiErrorBoundary.RunUiAsync(owner, action, what);
        }
        else
        {
            await action();
        }
    }

    private async Task CopyShaAsync(string sha) =>
        await ClipboardCopy.TrySetTextAsync(
            this,
            sha,
            exception => ViewErrors.Failed("Could not copy to the clipboard. Try again.", exception));

    private static bool IsContextMenuKey(KeyEventArgs e) =>
        (e.Key == Key.Apps && e.KeyModifiers == KeyModifiers.None)
        || (e.Key == Key.F10 && e.KeyModifiers == KeyModifiers.Shift);

    private void OnCommitKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not ListBox list)
        {
            return;
        }

        if (IsContextMenuKey(e))
        {
            var commit = list.SelectedItem as BranchCompareCommitItem
                ?? (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as BranchCompareCommitItem;
            if (commit is null)
            {
                return;
            }

            e.Handled = true;
            var anchor = list.ContainerFromItem(commit) as Control ?? list;
            ShowCommitMenu(anchor, commit, showAtPointer: false);
            return;
        }

        if (e.Key == Key.Space && e.KeyModifiers == KeyModifiers.None)
        {
            if (list.SelectedItem is BranchCompareCommitItem commit)
            {
                e.Handled = true;
                _viewModel?.PreviewCommit(commit);
            }

            return;
        }

        if (e.Key is Key.PageUp or Key.PageDown && e.KeyModifiers == KeyModifiers.None)
        {
            MoveCommitSelectionByPage(list, e.Key == Key.PageDown);
            e.Handled = true;
            return;
        }

        if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        var activated = list.SelectedItem as BranchCompareCommitItem
            ?? (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as BranchCompareCommitItem;
        if (activated is null)
        {
            return;
        }

        e.Handled = true;
        _viewModel?.ActivateCommit(activated);
    }

    private static void MoveCommitSelectionByPage(ListBox list, bool down)
    {
        var count = list.ItemCount;
        if (count == 0)
        {
            return;
        }

        var current = list.SelectedIndex;
        var visible = 0;
        foreach (var realized in list.GetRealizedContainers())
        {
            if (realized is { IsVisible: true, Bounds.Height: > 0 })
            {
                visible++;
            }
        }

        var page = Math.Max(1, visible - 1);
        var next = current < 0
            ? (down ? 0 : count - 1)
            : Math.Clamp(current + (down ? page : -page), 0, count - 1);
        if (next == current)
        {
            return;
        }

        list.SelectedIndex = next;
        list.ScrollIntoView(next);
        list.UpdateLayout();
        if (list.ContainerFromIndex(next) is Control { Focusable: true } nextContainer)
        {
            nextContainer.Focus(NavigationMethod.Directional);
        }
    }

    private void OnFolderChevronClick(object? _, RoutedEventArgs e)
    {
        if (e.Source is TreeChevron { DataContext: FileFolderRow folder })
        {
            e.Handled = true;
            _viewModel?.ToggleFolder(folder);
        }
    }

    private void OnFilesDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is not Visual source || TreeChevron.IsSourceOf(e))
        {
            return;
        }

        if (source.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is FileFolderRow folder)
        {
            e.Handled = true;
            _viewModel?.ToggleFolder(folder);
        }
    }

    private void OnFilesKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None
            || _viewModel is not { FileRows: { } rows } viewModel
            || sender is not ListBox list)
        {
            return;
        }

        var row = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as ITreeRow
            ?? list.SelectedItem as ITreeRow;
        if (row is null)
        {
            return;
        }

        var (action, target) = TreeKeys.ActionFor(rows, row, e.Key);
        if (action == TreeKeyAction.None)
        {
            // Enter on a file row has no action of its own; it must not press the Close button.
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
            }

            return;
        }

        e.Handled = true;
        if (action == TreeKeyAction.Select)
        {
            viewModel.SelectedFileRow = target;
            FocusRow(list, target);
            return;
        }

        viewModel.SetFolderExpanded((FileFolderRow)target, action == TreeKeyAction.Expand);
        FocusRow(list, target is FileFolderRow folder ? folder : target);
    }

    private static void FocusRow(ListBox list, ITreeRow row)
    {
        list.ScrollIntoView(row);
        list.UpdateLayout();
        list.ContainerFromItem(row)?.Focus(NavigationMethod.Directional);
    }
}
