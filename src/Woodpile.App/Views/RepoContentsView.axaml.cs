using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed partial class RepoContentsView : UserControl
{
    private bool _keepFindFocusOnMatchClick;

    public RepoContentsView()
    {
        InitializeComponent();
        FolderList.AddHandler(KeyDownEvent, OnFolderListKeyDown, RoutingStrategies.Bubble, handledEventsToo: true);
        FindBox.KeyDown += OnFindBoxKeyDown;
        AddHandler(PointerPressedEvent, OnViewPointerPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnViewPointerReleased, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private RepoBrowserViewModel? ViewModel => DataContext as RepoBrowserViewModel;

    public Func<RepoTreeRow, Task>? EntryOpener { get; set; }

    /// <summary>Shows the search box and moves the focus to it.</summary>
    public void OpenFind()
    {
        var viewModel = ViewModel;
        if (viewModel is not { HasContentsLines: true })
        {
            return;
        }

        var generation = viewModel.ContentsGeneration;
        viewModel.OpenContentsFind();
        Dispatcher.UIThread.Post(
            () =>
            {
                if (ReferenceEquals(ViewModel, viewModel) && viewModel.ContentsGeneration == generation &&
                    viewModel.IsContentsFindVisible && FindBox.IsEffectivelyVisible)
                {
                    FindBox.Focus();
                    FindBox.SelectAll();
                }
            },
            DispatcherPriority.Loaded);
    }

    public bool FocusContent()
    {
        if (ViewModel is not { } viewModel)
        {
            return false;
        }

        if (viewModel.HasContentsLines)
        {
            return ContentsControl.Focus();
        }

        if (viewModel.HasContentsEntries)
        {
            if (FolderList.ItemCount == 0)
            {
                return false;
            }

            if (FolderList.SelectedIndex < 0)
            {
                FolderList.SelectedIndex = 0;
            }

            var selected = FolderList.SelectedItem;
            if (selected is not null)
            {
                FolderList.ScrollIntoView(selected);
                FolderList.UpdateLayout();
                if (FolderList.ContainerFromItem(selected) is Control item && item.Focus())
                {
                    return true;
                }
            }

            return false;
        }

        return Focus();
    }

    public void CloseFind()
    {
        ViewModel?.CloseContentsFind();
        FocusContent();
    }

    public void ScrollToMatch(RepoContentsScrollTarget target) =>
        ContentsControl.ScrollToMatch(target.Line, target.Column, target.Length);

    public void Cleanup()
    {
        EntryOpener = null;
        ContentsControl.Lines = null;
        ContentsControl.Syntax = null;
        ContentsControl.Model = null;
        ContentsControl.CurrentLine = 0;
        FolderList.ItemsSource = null;
        FindBox.Text = string.Empty;
    }

    private void OnViewPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var source = e.Source as Visual;
        var button = source as Button ?? source?.FindAncestorOfType<Button>();
        _keepFindFocusOnMatchClick = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed &&
            (ReferenceEquals(button, PreviousMatchButton) || ReferenceEquals(button, NextMatchButton)) &&
            FindBox.IsKeyboardFocusWithin;
    }

    private void OnViewPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        _keepFindFocusOnMatchClick = false;
    }

    private void OnPreviousMatchClick(object? sender, RoutedEventArgs e) => NavigateMatch(forward: false);

    private void OnNextMatchClick(object? sender, RoutedEventArgs e) => NavigateMatch(forward: true);

    private void NavigateMatch(bool forward)
    {
        var restoreFindFocus = _keepFindFocusOnMatchClick;
        _keepFindFocusOnMatchClick = false;
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        viewModel.FindInContents(forward);
        if (restoreFindFocus)
        {
            FindBox.Focus();
        }
    }

    private void OnFindBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CloseFind();
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            viewModel.FindInContents(forward: !e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        }
    }

    protected override async void OnKeyDown(KeyEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        await UiErrorBoundary.RunUiAsync(owner, async () =>
        {
            base.OnKeyDown(e);
            if (e.Handled || ViewModel is not { } viewModel || !viewModel.HasContentsLines)
            {
                return;
            }

            var focused = owner.FocusManager?.GetFocusedElement();
            if (e.Key == Key.F3 && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift)
            {
                e.Handled = true;
                viewModel.FindInContents(forward: e.KeyModifiers == KeyModifiers.None);
            }
            else if (focused is not TextBox
                     && e.KeyModifiers == Shortcuts.PlatformModifier
                     && e.Key == Key.C)
            {
                e.Handled = true;
                await CopyCurrentLineAsync(viewModel);
            }
        }, "Browse files");
    }

    private async void OnFolderListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.None
            || FolderList.SelectedItem is not RepoTreeRow row
            || TopLevel.GetTopLevel(this) is not Window owner
            || ViewModel is not { } viewModel)
        {
            return;
        }

        e.Handled = true;
        var opener = EntryOpener;
        await UiErrorBoundary.RunUiAsync(owner,
            () => opener is not null ? opener(row) : viewModel.OpenContentsEntryAsync(row), "Browse files");
    }

    private async void OnFolderDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner || ViewModel is not { } viewModel)
        {
            return;
        }

        await UiErrorBoundary.RunUiAsync(owner, async () =>
        {
            if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>() is { DataContext: RepoTreeRow row })
            {
                e.Handled = true;
                var opener = EntryOpener;
                await (opener is not null ? opener(row) : viewModel.OpenContentsEntryAsync(row));
            }
        }, "Browse files");
    }

    private async Task CopyCurrentLineAsync(RepoBrowserViewModel viewModel) =>
        await ClipboardCopy.TrySetTextAsync(this, viewModel.CurrentContentsLineText);
}
