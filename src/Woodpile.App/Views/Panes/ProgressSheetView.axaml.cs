using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

/// <summary>The sheet that shows the progress and the output of a git command.</summary>
public sealed partial class ProgressSheetView : Grid
{
    private Control? _focusBeforeProgress;
    private bool _scrollProgressLogToEnd;

    public ProgressSheetView()
    {
        InitializeComponent();
        PropertyChanged += OnProgressOverlayPropertyChanged;
        ProgressCancelButton.PropertyChanged += OnProgressCancelButtonPropertyChanged;
        ProgressLogBox.TextChanged += (_, _) => _scrollProgressLogToEnd = true;
        ProgressLogBox.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && ProgressLogBox.IsVisible)
            {
                _scrollProgressLogToEnd = true;
            }
        };
        ProgressLogBox.LayoutUpdated += (_, _) => ScrollProgressLogToEndOnLayout();
    }

    internal MainWindow Owner { get; set; } = null!;

    internal void LimitLogHeight(double height) => ProgressLogBox.MaxHeight = height;

    private void OnProgressOverlaySizeChanged(object? sender, SizeChangedEventArgs e)
    {
        ProgressCard.Width = ProgressSheetWidth.For(e.NewSize.Width);
    }

    private void OnProgressOverlayPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != IsVisibleProperty)
        {
            return;
        }

        if (IsVisible)
        {
            var focused = Owner.GetFocusedControl();
            if (focused is not null && !MainWindow.IsWithin(focused, this))
            {
                _focusBeforeProgress = focused;
            }

            Dispatcher.UIThread.Post(() => Owner.FocusWhenNoDialog(() =>
            {
                if (IsVisible)
                {
                    (ProgressCancelButton.IsVisible ? ProgressCancelButton : ProgressCloseButton).Focus();
                }
            }));
            return;
        }

        var target = _focusBeforeProgress;
        _focusBeforeProgress = null;
        if (target is null)
        {
            return;
        }

        Dispatcher.UIThread.Post(() => Owner.FocusWhenNoDialog(() =>
        {
            // The sheet of the next command can be open already. It gives the focus back when it closes.
            if (IsVisible)
            {
                _focusBeforeProgress ??= target;
            }
            else if (target.IsEffectivelyEnabled && target.IsEffectivelyVisible)
            {
                target.Focus();
            }
        }));
    }

    private void OnProgressCancelButtonPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != IsVisibleProperty || ProgressCancelButton.IsVisible || !ProgressCancelButton.IsFocused)
        {
            return;
        }

        Dispatcher.UIThread.Post(() => Owner.FocusWhenNoDialog(() =>
        {
            if (IsVisible)
            {
                ProgressCloseButton.Focus();
            }
        }));
    }

    private void ScrollProgressLogToEndOnLayout()
    {
        if (!_scrollProgressLogToEnd || !ProgressLogBox.IsVisible)
        {
            return;
        }

        var scrollViewer = ProgressLogBox.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        if (scrollViewer is null || scrollViewer.Extent.Height <= 0)
        {
            return;
        }

        var maxOffset = Math.Max(0, scrollViewer.Extent.Height - scrollViewer.Viewport.Height);
        if (Math.Abs(scrollViewer.Offset.Y - maxOffset) > 0.5)
        {
            scrollViewer.Offset = new Vector(scrollViewer.Offset.X, maxOffset);
        }

        _scrollProgressLogToEnd = false;
    }

    private async void OnProgressCopyOutputClick(object? sender, RoutedEventArgs e)
    {
        await Owner.RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
            {
                await Owner.CopyTextAsync(tab.Progress.Log);
            }
        }, "Copy output");
    }

    private async void OnProgressCancelClick(object? sender, RoutedEventArgs e)
    {
        await Owner.RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
            {
                await Owner.RequestProgressStopAsync(tab);
            }
        }, "Stop operation");
    }

    private void OnProgressCloseClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
        {
            tab.Progress.Dismiss();
        }
    }

    private void OnProgressShowOutputChanged(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel
            && viewModel.ActiveTab is { Progress: { } progress }
            && sender is CheckBox checkBox)
        {
            // On an error the output is shown automatically; do not store that as the user preference.
            if (progress.HasError)
            {
                return;
            }

            var value = checkBox.IsChecked == true;
            if (value == viewModel.ShowFullOutput)
            {
                return;
            }

            viewModel.ShowFullOutput = value;
            viewModel.PersistPreferences();
        }
    }
}
