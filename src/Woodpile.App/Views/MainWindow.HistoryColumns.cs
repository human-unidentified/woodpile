using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Woodpile.App.Controls;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;
using Woodpile.Platform.Storage;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private void ApplyGraphColumnWidth(RepoTabViewModel? tab)
    {
        if (tab is null || HistoryHeaderGrid.ColumnDefinitions.Count < 9)
        {
            return;
        }

        var width = tab.HasCustomGraphWidth || tab.MaxGraphLane < 0
            ? Math.Max(HistoryGraphMinWidth, tab.HistoryColumns.GraphWidth.Value)
            : AutoFitHistoryGraphWidth(tab);
        if (Math.Abs(tab.HistoryColumns.GraphWidth.Value - width) > 0.5)
        {
            tab.HistoryColumns.GraphWidth = new GridLength(width);
        }

        var column = HistoryHeaderGrid.ColumnDefinitions[0];
        if (Math.Abs(column.Width.Value - width) > 0.5)
        {
            column.Width = new GridLength(width);
        }
    }

    private static double AutoFitHistoryGraphWidth(RepoTabViewModel tab) =>
        Math.Clamp(
            CommitGraphControl.RequiredWidthForMaxLane(tab.MaxGraphLane),
            HistoryGraphMinWidth,
            HistoryGraphMaxWidth);

    private void ApplyHistoryColumnWidths(MainWindowViewModel viewModel)
    {
        if (HistoryHeaderGrid.ColumnDefinitions.Count < 9)
        {
            return;
        }

        var columns = HistoryHeaderGrid.ColumnDefinitions;
        columns[0].Width = new GridLength(viewModel.HistoryGraphColumnWidth);
        if (_currentLayout == "Right")
        {
            return;
        }

        columns[4].Width = new GridLength(viewModel.HistoryAuthorColumnWidth);
        columns[6].Width = new GridLength(viewModel.HistoryDateColumnWidth);
        columns[8].Width = new GridLength(viewModel.HistoryCommitColumnWidth);
    }

    private void ApplyHistoryHeaderMode(string layout)
    {
        if (HistoryHeaderGrid.ColumnDefinitions.Count < 9)
        {
            return;
        }

        var compact = layout == "Right";
        HistoryDescriptionSplitter.IsVisible = !compact;
        HistoryAuthorHeader.IsVisible = !compact;
        HistoryAuthorSplitter.IsVisible = !compact;
        HistoryDateHeader.IsVisible = !compact;
        HistoryDateSplitter.IsVisible = !compact;
        HistoryCommitHeader.IsVisible = !compact;

        var columns = HistoryHeaderGrid.ColumnDefinitions;
        if (compact)
        {
            for (var index = 3; index < columns.Count; index++)
            {
                columns[index].MinWidth = 0;
                columns[index].Width = new GridLength(0);
            }

            return;
        }

        var viewModel = DataContext as MainWindowViewModel;
        columns[3].MinWidth = 0;
        columns[3].Width = new GridLength(LayoutLimits.SplitterSize);
        columns[4].MinWidth = HistoryAuthorMinWidth;
        columns[4].Width = new GridLength(viewModel?.HistoryAuthorColumnWidth ?? Settings.LayoutSettings.HistoryColumnSettings.DefaultAuthor);
        columns[5].MinWidth = 0;
        columns[5].Width = new GridLength(LayoutLimits.SplitterSize);
        columns[6].MinWidth = HistoryDateMinWidth;
        columns[6].Width = new GridLength(viewModel?.HistoryDateColumnWidth ?? Settings.LayoutSettings.HistoryColumnSettings.DefaultDate);
        columns[7].MinWidth = 0;
        columns[7].Width = new GridLength(LayoutLimits.SplitterSize);
        columns[8].MinWidth = HistoryCommitMinWidth;
        columns[8].Width = new GridLength(viewModel?.HistoryCommitColumnWidth ?? Settings.LayoutSettings.HistoryColumnSettings.DefaultCommit);
    }

    private void OnHistoryGraphSplitterDragDelta(object? sender, VectorEventArgs e)
    {
        _historyGraphDragMoved = true;
    }

    private void OnHistoryGraphSplitterDragCompleted(object? sender, VectorEventArgs e)
    {
        if (!_historyGraphDragMoved)
        {
            return;
        }

        _historyGraphDragMoved = false;
        if (DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab
            || HistoryHeaderGrid.ColumnDefinitions.Count < 9)
        {
            return;
        }

        var column = HistoryHeaderGrid.ColumnDefinitions[0];
        var width = Math.Max(
            HistoryGraphMinWidth,
            column.Width.GridUnitType == GridUnitType.Pixel ? column.Width.Value : column.ActualWidth);
        tab.HasCustomGraphWidth = true;
        tab.HistoryColumns.GraphWidth = new GridLength(width);
        viewModel.SaveRepositoryHistoryGraphWidth(tab.RepoPath, width);
    }

    private void OnHistoryGraphSplitterDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab
            || HistoryHeaderGrid.ColumnDefinitions.Count < 9)
        {
            return;
        }

        _historyGraphDragMoved = false;
        tab.HasCustomGraphWidth = false;
        viewModel.ClearRepositoryHistoryGraphWidth(tab.RepoPath);
        ApplyGraphColumnWidth(tab);
        e.Handled = true;
    }

    private void OnHistoryDescriptionSplitterDoubleTapped(object? sender, TappedEventArgs e) =>
        AutoFitHistoryDetailColumns(e, author: true);

    private void OnHistoryAuthorSplitterDoubleTapped(object? sender, TappedEventArgs e) =>
        AutoFitHistoryDetailColumns(e, author: true, date: true);

    private void OnHistoryDateSplitterDoubleTapped(object? sender, TappedEventArgs e) =>
        AutoFitHistoryDetailColumns(e, date: true, commit: true);

    private void AutoFitHistoryDetailColumns(TappedEventArgs e, bool author = false, bool date = false, bool commit = false)
    {
        if (_currentLayout == "Right"
            || DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab
            || HistoryHeaderGrid.ColumnDefinitions.Count < 9)
        {
            return;
        }

        var fontSize = HistoryAuthorHeader.FontSize > 0 ? HistoryAuthorHeader.FontSize : 12;
        var columns = HistoryHeaderGrid.ColumnDefinitions;
        if (author)
        {
            var width = Math.Max(HistoryAuthorMinWidth, MeasureHistoryAuthorWidth(tab, fontSize));
            tab.HistoryColumns.AuthorWidth = new GridLength(width);
            columns[4].Width = new GridLength(width);
        }

        if (date)
        {
            var width = Math.Max(HistoryDateMinWidth, MeasureHistoryDateWidth(fontSize));
            tab.HistoryColumns.DateWidth = new GridLength(width);
            columns[6].Width = new GridLength(width);
        }

        if (commit)
        {
            var width = Math.Max(HistoryCommitMinWidth, MeasureHistoryCommitWidth(fontSize));
            tab.HistoryColumns.CommitWidth = new GridLength(width);
            columns[8].Width = new GridLength(width);
        }

        viewModel.UpdateHistoryColumnWidths(tab.HistoryColumns);
        viewModel.PersistPreferences();
        e.Handled = true;
    }

    private void OnHistoryHeaderLayoutUpdated(object? sender, EventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab
            || HistoryHeaderGrid.ColumnDefinitions.Count < 9)
        {
            return;
        }

        var columns = HistoryHeaderGrid.ColumnDefinitions;
        var widths = tab.HistoryColumns;
        var graphWidth = columns[0].ActualWidth;
        if (double.IsNaN(graphWidth) || graphWidth <= 0)
        {
            return;
        }

        if (_currentLayout == "Right")
        {
            var targetGraphWidth = graphWidth;
            if (HistoryHeaderGrid.Bounds.Width > 9)
            {
                var maxGraphWidth = HistoryHeaderGrid.Bounds.Width
                    - LayoutLimits.SplitterSize
                    - HistoryDescriptionMinWidth;
                targetGraphWidth = Math.Min(graphWidth, Math.Max(HistoryGraphMinWidth, maxGraphWidth));
            }

            ApplyHistoryColumnWidth(columns[0], targetGraphWidth, widths.GraphWidth, value => widths.GraphWidth = value, HistoryGraphMinWidth);
            return;
        }

        var actual = new[]
        {
            graphWidth,
            columns[4].ActualWidth,
            columns[6].ActualWidth,
            columns[8].ActualWidth,
        };
        if (actual.Any(width => double.IsNaN(width) || width <= 0))
        {
            return;
        }

        var fixedWidths = actual;
        if (HistoryHeaderGrid.Bounds.Width > 9)
        {
            var splittersWidth = 0.0;
            foreach (var index in new[] { 1, 3, 5, 7 })
            {
                var splitter = columns[index].ActualWidth;
                splittersWidth += splitter > 0 ? splitter : LayoutLimits.SplitterSize;
            }

            fixedWidths = FitHistoryColumnWidths(
                HistoryHeaderGrid.Bounds.Width - splittersWidth - HistoryDescriptionMinWidth,
                actual);
        }

        ApplyHistoryColumnWidth(columns[0], fixedWidths[0], widths.GraphWidth, value => widths.GraphWidth = value, HistoryGraphMinWidth);
        ApplyHistoryColumnWidth(columns[4], fixedWidths[1], widths.AuthorWidth, value => widths.AuthorWidth = value, HistoryAuthorMinWidth);
        ApplyHistoryColumnWidth(columns[6], fixedWidths[2], widths.DateWidth, value => widths.DateWidth = value, HistoryDateMinWidth);
        ApplyHistoryColumnWidth(columns[8], fixedWidths[3], widths.CommitWidth, value => widths.CommitWidth = value, HistoryCommitMinWidth);
        viewModel.UpdateHistoryColumnWidths(widths);
    }

    private static void ApplyHistoryColumnWidth(
        ColumnDefinition column,
        double targetWidth,
        GridLength current,
        Action<GridLength> setter,
        double minimum)
    {
        var value = Math.Max(minimum, targetWidth);
        if (Math.Abs(column.Width.Value - value) > 0.5)
        {
            column.Width = new GridLength(value);
        }

        if (Math.Abs(current.Value - value) > 0.5)
        {
            setter(new GridLength(value));
        }
    }

    private double MeasureHistoryAuthorWidth(RepoTabViewModel tab, double fontSize)
    {
        var longest = string.Empty;
        if (tab.HistoryItems is HistoryItemsSource source)
        {
            var index = source.Index;
            for (var i = 0; i < source.Count; i++)
            {
                var author = index.GetAuthor(i);
                if (author.Length > longest.Length)
                {
                    longest = author;
                }
            }
        }
        else if (tab.HistoryItems is { } items)
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (items[i] is HistoryRow row && row.Author.Length > longest.Length)
                {
                    longest = row.Author;
                }
            }
        }

        var headerTypeface = new Typeface(
            HistoryAuthorHeader.FontFamily,
            HistoryAuthorHeader.FontStyle,
            HistoryAuthorHeader.FontWeight);
        var rowTypeface = new Typeface(FontFamily, FontStyle.Normal, FontWeight);
        return Math.Max(
            MeasureHistoryText(HistoryAuthorHeader.Text ?? "Author", headerTypeface, fontSize) + HistoryCellHorizontalPadding,
            MeasureHistoryText(longest, rowTypeface, fontSize) + HistoryCellHorizontalPadding);
    }

    private double MeasureHistoryDateWidth(double fontSize)
    {
        var headerTypeface = new Typeface(
            HistoryDateHeader.FontFamily,
            HistoryDateHeader.FontStyle,
            HistoryDateHeader.FontWeight);
        var rowTypeface = new Typeface(FontFamily, FontStyle.Normal, FontWeight);
        var width = MeasureHistoryText(HistoryDateHeader.Text ?? "Date", headerTypeface, fontSize)
            + HistoryCellHorizontalPadding;
        foreach (var sample in new[] { "just now", "59 min ago", "23 h ago", "yesterday", "6 days ago", "2024-12-31" })
        {
            width = Math.Max(
                width,
                MeasureHistoryText(sample, rowTypeface, fontSize) + HistoryCellHorizontalPadding);
        }

        return width;
    }

    private double MeasureHistoryCommitWidth(double fontSize)
    {
        var headerTypeface = new Typeface(
            HistoryCommitHeader.FontFamily,
            HistoryCommitHeader.FontStyle,
            HistoryCommitHeader.FontWeight);
        var rowTypeface = new Typeface(
            UiTokens.MonoFontFamily,
            FontStyle.Normal,
            FontWeight.Normal);
        return Math.Max(
            MeasureHistoryText(HistoryCommitHeader.Text ?? "Commit", headerTypeface, fontSize) + HistoryCellHorizontalPadding,
            MeasureHistoryText("0000000", rowTypeface, fontSize) + HistoryCellHorizontalPadding);
    }

    private static double MeasureHistoryText(string text, Typeface typeface, double fontSize) =>
        string.IsNullOrEmpty(text)
            ? 0
            : new FormattedText(
                text,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                FontSafety.EnsureTypeface(typeface, FontManager.Current.DefaultFontFamily),
                fontSize,
                Brushes.Black).Width;

    private static double[] FitHistoryColumnWidths(double available, double[] current)
    {
        var minimums = new[]
        {
            HistoryGraphMinWidth,
            HistoryAuthorMinWidth,
            HistoryDateMinWidth,
            HistoryCommitMinWidth,
        };
        var total = 0.0;
        var minimumTotal = 0.0;
        for (var i = 0; i < current.Length; i++)
        {
            total += current[i];
            minimumTotal += minimums[i];
        }

        if (available <= 0 || total <= available)
        {
            return current;
        }

        if (available <= minimumTotal)
        {
            return minimums;
        }

        var result = new double[current.Length];
        var otherMinimumTotal = minimumTotal - minimums[0];
        var maxGraphWidth = Math.Max(minimums[0], available - otherMinimumTotal);
        result[0] = Math.Clamp(current[0], minimums[0], maxGraphWidth);

        var otherAvailable = Math.Max(otherMinimumTotal, available - result[0]);
        var otherTotal = 0.0;
        for (var i = 1; i < current.Length; i++)
        {
            otherTotal += current[i];
        }

        if (otherTotal <= otherAvailable)
        {
            return result;
        }

        var scale = otherAvailable / otherTotal;
        var scaledTotal = 0.0;
        for (var i = 1; i < current.Length; i++)
        {
            result[i] = Math.Max(minimums[i], current[i] * scale);
            scaledTotal += result[i];
        }

        if (scaledTotal > otherAvailable)
        {
            var headroom = scaledTotal - otherMinimumTotal;
            var excess = scaledTotal - otherAvailable;
            var factor = headroom > 0 ? Math.Max(0, 1 - (excess / headroom)) : 0;
            for (var i = 1; i < result.Length; i++)
            {
                result[i] = minimums[i] + (result[i] - minimums[i]) * factor;
            }
        }

        return result;
    }
}
