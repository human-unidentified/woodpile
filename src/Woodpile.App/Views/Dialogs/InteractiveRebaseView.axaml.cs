using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

/// <summary>The commits of an interactive rebase, the actions on them, and the details of the selected one.</summary>
public sealed partial class InteractiveRebaseView : UserControl
{
    private readonly CommitFilesListSync _filesSync;
    private InteractiveRebaseViewModel? _viewModel;
    private bool _isShowingItems;

    public InteractiveRebaseView()
    {
        InitializeComponent();
        _filesSync = new CommitFilesListSync(FilesList, () => _viewModel?.Details);
        RowsList.AddHandler(KeyDownEvent, OnRowsKeyDown, RoutingStrategies.Tunnel);
        RowsList.AddHandler(Button.ClickEvent, OnRowChevronClick);
        // The shortcuts belong to the list, so it takes the focus back after a button.
        Actions.AddHandler(Button.ClickEvent, (_, _) => RevealSelected(focus: true));
        FilesList.AddHandler(KeyDownEvent, OnFilesKeyDown, RoutingStrategies.Tunnel);
        FilesList.AddHandler(Button.ClickEvent, OnFolderChevronClick);
        FilesList.SizeChanged += _filesSync.OnSizeChanged;
        InitializeDrag();
    }

    public void FocusSelected() => RevealSelected(focus: true);

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null || DataContext is not InteractiveRebaseViewModel viewModel)
        {
            return;
        }

        _viewModel = viewModel;
        viewModel.ItemsChanged += ShowItems;
        viewModel.Details.CommitSelectionChanged += _filesSync.ApplySelection;
        viewModel.Details.CommitRowsClearing += _filesSync.OnRowsClearing;
        viewModel.Details.CommitRowsShown += _filesSync.ShowRows;
        ShowItems();
    }

    public void Detach()
    {
        if (_viewModel is not { } viewModel)
        {
            return;
        }

        EndDrag();
        _viewModel = null;
        viewModel.ItemsChanged -= ShowItems;
        viewModel.Details.CommitSelectionChanged -= _filesSync.ApplySelection;
        viewModel.Details.CommitRowsClearing -= _filesSync.OnRowsClearing;
        viewModel.Details.CommitRowsShown -= _filesSync.ShowRows;
        DiffHost.Lines = null;
    }

    private void ShowItems()
    {
        if (_viewModel is not { } viewModel)
        {
            return;
        }

        // The dragged line belongs to the old list.
        EndDrag();
        var hadFocus = RowsList.IsKeyboardFocusWithin;
        _isShowingItems = true;
        try
        {
            RowsList.ItemsSource = viewModel.Items;
            RowsList.SelectedItem = viewModel.SelectedItem;
        }
        finally
        {
            _isShowingItems = false;
        }

        RevealSelected(hadFocus);
    }

    private void RevealSelected(bool focus)
    {
        if (RowsList.SelectedItem is not { } selected)
        {
            return;
        }

        RowsList.ScrollIntoView(selected);
        if (focus)
        {
            // Only the container of an item can have the focus, and a new item gets it at the next layout.
            RowsList.UpdateLayout();
            RowsList.ContainerFromItem(selected)?.Focus(NavigationMethod.Directional);
        }
    }

    private void OnRowSelectionChanged(object? _, SelectionChangedEventArgs _1)
    {
        if (!_isShowingItems && _viewModel is { } viewModel && RowsList.SelectedItem is RebaseListItem item)
        {
            viewModel.SelectedItem = item;
        }
    }

    private void OnRowsKeyDown(object? _, KeyEventArgs e)
    {
        if (_viewModel is not { SelectedItem: { } item } viewModel)
        {
            return;
        }

        var handled = true;
        switch (e.Key, e.KeyModifiers)
        {
            case (Key.Up, KeyModifiers.Alt):
                viewModel.Move(-1);
                break;
            case (Key.Down, KeyModifiers.Alt):
                viewModel.Move(1);
                break;
            case (Key.S, KeyModifiers.None):
                viewModel.Squash();
                break;
            case (Key.U, KeyModifiers.None):
                viewModel.TakeOut();
                break;
            case (Key.Z, KeyModifiers.Control):
                viewModel.Undo();
                break;
            case (Key.Delete, KeyModifiers.None):
                viewModel.ToggleDeleted();
                break;
            case (Key.Right, KeyModifiers.None):
                viewModel.SetExpanded(item, true);
                break;
            case (Key.Left, KeyModifiers.None) when item.IsMember:
                viewModel.SelectGroup(item);
                RowsList.SelectedItem = viewModel.SelectedItem;
                RevealSelected(focus: true);
                break;
            case (Key.Left, KeyModifiers.None):
                viewModel.SetExpanded(item, false);
                break;
            case (Key.Enter, KeyModifiers.None):
                if (item.IsFolder)
                {
                    viewModel.SetExpanded(item, !item.IsExpanded);
                }

                break;
            case (Key.F2, KeyModifiers.None):
                EditMessage();
                break;
            default:
                handled = false;
                break;
        }

        e.Handled |= handled;
    }

    private void OnRowChevronClick(object? _, RoutedEventArgs e)
    {
        if (e.Source is TreeChevron { DataContext: RebaseListItem item })
        {
            e.Handled = true;
            _viewModel?.SetExpanded(item, !item.IsExpanded);
        }
    }

    private void OnRowDoubleTapped(object? _, TappedEventArgs e)
    {
        if (!TreeChevron.IsSourceOf(e)
            && (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is RebaseListItem { IsFolder: true } item)
        {
            e.Handled = true;
            _viewModel?.SetExpanded(item, !item.IsExpanded);
        }
    }

    private void OnResetClick(object? _, RoutedEventArgs _1) => _viewModel?.Reset();

    private void OnSquashClick(object? _, RoutedEventArgs _1) => _viewModel?.Squash();

    private void OnTakeOutClick(object? _, RoutedEventArgs _1) => _viewModel?.TakeOut();

    private void OnUndoClick(object? _, RoutedEventArgs _1) => _viewModel?.Undo();

    private void OnDeleteClick(object? _, RoutedEventArgs _1) => _viewModel?.ToggleDeleted();

    private void OnMoveDownClick(object? _, RoutedEventArgs _1) => _viewModel?.Move(1);

    private void OnMoveUpClick(object? _, RoutedEventArgs _1) => _viewModel?.Move(-1);

    private void OnEditMessageClick(object? _, RoutedEventArgs _1) => EditMessage();

    private async void EditMessage()
    {
        if (TopLevel.GetTopLevel(this) is not Window owner || _viewModel is not { CanEditMessage: true } viewModel)
        {
            return;
        }

        await UiErrorBoundary.RunUiAsync(owner, async () =>
        {
            if (await new CommitMessageDialog(viewModel.CreateMessageRequest()).ShowDialog<string?>(owner) is { } message)
            {
                viewModel.SetMessage(message);
            }
        }, "Edit message");
    }

    private void OnFilesSelectionChanged(object? _, SelectionChangedEventArgs _1) => _filesSync.OnSelectionChanged();

    private void OnFolderChevronClick(object? _, RoutedEventArgs e)
    {
        if (e.Source is TreeChevron { DataContext: FileFolderRow folder })
        {
            e.Handled = true;
            _viewModel?.Details.SetCommitFolderExpanded(folder, !folder.IsExpanded);
        }
    }

    private void OnFilesDoubleTapped(object? _, TappedEventArgs e)
    {
        if (!TreeChevron.IsSourceOf(e)
            && (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is FileFolderRow folder)
        {
            e.Handled = true;
            _viewModel?.Details.SetCommitFolderExpanded(folder, !folder.IsExpanded);
        }
    }

    private void OnFilesKeyDown(object? _, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None
            || _viewModel?.Details is not { CommitFileRows: { } rows } details
            || FilesList.SelectedItem is not ITreeRow row)
        {
            return;
        }

        var (action, target) = TreeKeys.ActionFor(rows, row, e.Key);
        if (action == TreeKeyAction.None)
        {
            return;
        }

        e.Handled = true;
        if (action == TreeKeyAction.Select)
        {
            details.SelectCommitRows([target]);
        }
        else
        {
            details.SetCommitFolderExpanded((FileFolderRow)target, action == TreeKeyAction.Expand);
        }

        FilesList.ScrollIntoView(target);
        FilesList.UpdateLayout();
        FilesList.ContainerFromItem(target)?.Focus(NavigationMethod.Directional);
    }
}
