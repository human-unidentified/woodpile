using Avalonia.Controls;
using Avalonia.Interactivity;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private void ApplyCommandLogRow(bool visible)
    {
        if (RootGrid.RowDefinitions.Count < 7)
        {
            return;
        }

        var row = RootGrid.RowDefinitions[5];
        var windowHeight = Bounds.Height > 0
            ? Bounds.Height
            : (DataContext as MainWindowViewModel)?.WindowHeight ?? 800;
        // The window grows with the log, so the history and the details keep their own minimum height.
        var spaceForLog = windowHeight - _baseMinHeight - LayoutLimits.SplitterSize;
        var maxHeight = Math.Max(CommandLogFloorHeight, Math.Min(windowHeight * CommandLogMaxHeightRatio, spaceForLog));
        MinHeight = visible
            ? _baseMinHeight + CommandLogFloorHeight + LayoutLimits.SplitterSize
            : _baseMinHeight;
        if (visible)
        {
            row.MinHeight = CommandLogFloorHeight;
            row.MaxHeight = maxHeight;
            row.Height = new GridLength(Math.Min(Math.Max(CommandLogFloorHeight, _commandLogHeight), maxHeight));
        }
        else
        {
            if (row.ActualHeight > 0)
            {
                _commandLogHeight = Math.Min(row.ActualHeight, maxHeight);
            }

            row.MinHeight = 0;
            row.MaxHeight = double.PositiveInfinity;
            row.Height = new GridLength(0);
        }
    }

    internal void OnToggleCommandLogClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.ToggleCommandLog();
        }
    }
}
