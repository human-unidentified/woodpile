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
        if (_syncingCommits || sender is not ListBox list || list.SelectedItem is null)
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
    }

    private void OnCommitTapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is BranchCompareCommitItem commit)
        {
            e.Handled = true;
            _viewModel?.ActivateCommit(commit);
        }
    }

    private void OnCommitKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.None || sender is not ListBox list)
        {
            return;
        }

        var commit = list.SelectedItem as BranchCompareCommitItem
            ?? (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as BranchCompareCommitItem;
        if (commit is null)
        {
            return;
        }

        e.Handled = true;
        _viewModel?.ActivateCommit(commit);
    }

    private void OnFolderChevronClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: FileFolderRow folder })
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
