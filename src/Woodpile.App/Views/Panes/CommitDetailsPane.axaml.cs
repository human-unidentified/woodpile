using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;
using Woodpile.Platform.Storage;

namespace Woodpile.App.Views;

/// <summary>The details of the selected commit: the message, the file list and the diff.</summary>
public sealed partial class CommitDetailsPane : Border
{
    private const double BottomCommitHeaderHeightRatio = 0.45;
    // The splitter above the Files label and the space around the label.
    private const double FilesLabelMargin = 16;
    // Message lines in the header and file rows below it, from the normal form to the compact ones.
    private static readonly (int BodyLines, int FileRows)[] BottomDetailsForms = [(2, 3), (1, 2)];
    private static readonly (int BodyLines, int FileRows)[] FixedDetailsForms = [(3, 3), (2, 2), (1, 2)];
    private const double MinClickTargetHeight = 24;

    private LayoutMode _layout = LayoutMode.Bottom;
    private bool _commitHeaderDragged;
    private double _commitFileRowHeight = MinClickTargetHeight;

    public CommitDetailsPane()
    {
        InitializeComponent();
        CommitFilesSync = new(CommitFilesList, () => Owner.SyncedTab?.CommitDetails);
        CommitFilesList.AddHandler(InputElement.KeyDownEvent, OnCommitFilesKeyDown, RoutingStrategies.Tunnel);
        CommitFilesList.SizeChanged += CommitFilesSync.OnSizeChanged;
        DetailsPlaceholderHint.Text = Shortcuts.Format("Ctrl+click a second commit to compare two commits");
        SizeChanged += (_, _) => UpdateCommitHeaderHeight();
        // The diff splitter of the Right layout changes this height only. A font change changes the label row.
        FilesBorder.SizeChanged += (_, _) => UpdateCommitHeaderHeight();
        CommitFilesHeader.SizeChanged += (_, _) => UpdateCommitHeaderHeight();
        CommitBodyText.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty)
            {
                CommitBodyScrollViewer.Offset = default;
            }
        };
    }

    protected override Type StyleKeyOverride => typeof(Border);

    internal MainWindow Owner { get; set; } = null!;

    internal CommitFilesListSync CommitFilesSync { get; }

    private void OnCommitFilesSelectionChanged(object? _, SelectionChangedEventArgs _1)
    {
        // A tab switch changes the items of the list before the window moves to the new tab.
        if (DataContext is MainWindowViewModel { ActiveTab: { } tab } && ReferenceEquals(tab, Owner.SyncedTab))
        {
            CommitFilesSync.OnSelectionChanged();
        }
    }

    private async void OnCommitFilesKeyDown(object? sender, KeyEventArgs e)
    {
        await Owner.RunUiAsync(async () =>
        {
            if (sender is not ListBox list || DataContext is not MainWindowViewModel { ActiveTab: { } tab })
            {
                return;
            }

            if (e.KeyModifiers == KeyModifiers.None)
            {
                e.Handled = Owner.CommitTree(tab) is { } tree && Owner.HandleTreeKey(tree, e.Source, e.Key);
                return;
            }

            if (!e.KeyModifiers.HasFlag(Shortcuts.PlatformModifier)
                || e.KeyModifiers.HasFlag(KeyModifiers.Shift)
                || e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            {
                return;
            }

            if (e.Key == Key.A)
            {
                e.Handled = true;
                list.SelectAll();
                return;
            }

            if (e.Key == Key.C)
            {
                var paths = tab.CommitDetails.SelectedCommitFiles.Select(file => file.Path).ToList();
                if (paths.Count > 0)
                {
                    e.Handled = true;
                    await Owner.CopyTextAsync(string.Join(Environment.NewLine, paths));
                }
            }
        }, "Commit files");
    }

    private void OnCommitMessageContextRequested(object? sender, ContextRequestedEventArgs e) => Owner.OnCommitMessageContextRequested(sender, e);

    private void OnCommitFileContextRequested(object? sender, ContextRequestedEventArgs e) => Owner.OnCommitFileContextRequested(sender, e);

    private void OnFileRowDoubleTapped(object? sender, TappedEventArgs e) => Owner.OnFileRowDoubleTapped(sender, e);

    private void OnRewordCommitClick(object? sender, RoutedEventArgs e) => Owner.OnRewordCommitClick(sender, e);

    private void OnFixupCommitClick(object? sender, RoutedEventArgs e) => Owner.OnFixupCommitClick(sender, e);

    private void OnDropCommitClick(object? sender, RoutedEventArgs e) => Owner.OnDropCommitClick(sender, e);

    private void OnBlameClick(object? sender, RoutedEventArgs e) => Owner.OnBlameClick(sender, e);

    private async void OnParentClick(object? sender, RoutedEventArgs e)
    {
        await Owner.RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel { ActiveTab: { } tab }
                && sender is Button { DataContext: SidebarRefItem item }
                && !string.IsNullOrEmpty(item.Sha))
            {
                await tab.SelectCommitByShaAsync(item.Sha);
            }
        }, "Open commit");
    }

    private async void OnCopyShaClick(object? sender, RoutedEventArgs e)
    {
        await Owner.RunUiAsync(async () =>
        {
            var sha = (DataContext as MainWindowViewModel)?.ActiveTab?.CommitDetails.SelectedCommit?.Sha;
            if (string.IsNullOrEmpty(sha))
            {
                return;
            }

            await Owner.CopyTextAsync(sha);
        }, "Copy commit SHA");
    }

    internal void UpdateCommitHeaderHeight()
    {
        var subjectLine = GetCommitLineHeight("UiFont14");
        var bodyLine = GetCommitLineHeight("UiFont12");
        var rowHeight = GetCommitRowHeight();

        CommitSubjectText.LineHeight = subjectLine;
        CommitSubjectText.Height = subjectLine * 2;
        CommitBodyText.LineHeight = bodyLine;
        CommitAuthorRow.Height = rowHeight;
        CommitParentsRow.Height = rowHeight;
        CommitActionsRow.Height = rowHeight;

        // The height depends on the panel size and the saved height, never on the commit.
        var saved = (DataContext as MainWindowViewModel)?.CommitHeaderHeight ?? 0;
        if (saved > 0 && GetCommitHeaderLimits() is var (min, max) && min <= max)
        {
            CommitHeaderBorder.Height = Math.Clamp(saved, min, max);
            return;
        }

        var panel = Bounds.Height - BorderThickness.Top;
        var room = _layout == LayoutMode.Right
            ? panel - LayoutLimits.DiffMinHeight - LayoutLimits.SplitterSize
            : panel;
        var height = GetCommitHeaderHeight(GetCommitDetailsForm(room).BodyLines);
        CommitHeaderBorder.Height = _layout == LayoutMode.Bottom
            ? Math.Max(height, Math.Floor(Bounds.Height * BottomCommitHeaderHeightRatio))
            : height;
    }

    // From one message line to the Files label with two file rows below it.
    private (double Min, double Max) GetCommitHeaderLimits()
    {
        var rowHeight = CommitFilesList.GetRealizedContainers()
            .Where(container => container.IsVisible)
            .Select(container => container.Bounds.Height)
            .DefaultIfEmpty(0)
            .Max();
        // A commit with no files has no row to measure.
        if (rowHeight > 0)
        {
            _commitFileRowHeight = rowHeight;
        }

        var border = FilesBorder.BorderThickness;
        var max = FilesBorder.Bounds.Height - border.Top - border.Bottom - LayoutLimits.SplitterSize
            - CommitFilesHeader.Bounds.Height - (2 * _commitFileRowHeight);
        return (GetCommitHeaderHeight(1), Math.Floor(max));
    }

    private void OnCommitHeaderSplitterDragDelta(object? sender, VectorEventArgs e)
    {
        if (e.Vector.Y != 0 && DataContext is MainWindowViewModel viewModel
            && GetCommitHeaderLimits() is var (min, max) && min <= max)
        {
            viewModel.CommitHeaderHeight = Math.Clamp(CommitHeaderBorder.Bounds.Height + e.Vector.Y, min, max);
            _commitHeaderDragged = true;
            UpdateCommitHeaderHeight();
        }
    }

    private void OnCommitHeaderSplitterDragCompleted(object? sender, VectorEventArgs e)
    {
        if (_commitHeaderDragged && DataContext is MainWindowViewModel viewModel)
        {
            _commitHeaderDragged = false;
            viewModel.SaveCommitHeaderHeight(viewModel.CommitHeaderHeight);
        }
    }

    private void OnCommitHeaderSplitterDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.SaveCommitHeaderHeight(0);
            UpdateCommitHeaderHeight();
        }
    }

    internal (int BodyLines, int FileRows) GetCommitDetailsForm(double room)
    {
        var forms = _layout == LayoutMode.Bottom ? BottomDetailsForms : FixedDetailsForms;
        foreach (var form in forms)
        {
            if (GetCommitDetailsHeight(form) <= room)
            {
                return form;
            }
        }

        return forms[^1];
    }

    // The commit header, the Files label and the file rows.
    internal double GetCommitDetailsHeight((int BodyLines, int FileRows) form) =>
        GetCommitHeaderHeight(form.BodyLines)
        + FilesLabelMargin + GetCommitLineHeight("UiFont11")
        + (form.FileRows * GetCommitLineHeight("UiFont12"));

    private double GetCommitHeaderHeight(int bodyLines)
    {
        var padding = CommitHeaderBorder.Padding;
        var border = CommitHeaderBorder.BorderThickness;
        return padding.Top + padding.Bottom + border.Top + border.Bottom
            + (2 * GetCommitLineHeight("UiFont14"))
            + (3 * GetCommitRowHeight())
            + (4 * UiTokens.Space(2))
            + (bodyLines * GetCommitLineHeight("UiFont12"));
    }

    private double GetCommitRowHeight() =>
        Math.Max(MinClickTargetHeight, Math.Ceiling(UiTokens.Size("UiFont12") * 4 / 3) + 8);

    private double GetCommitLineHeight(string fontKey) => Math.Ceiling(UiTokens.Size(fontKey) * 1.35);

    internal void ConfigureDetails(LayoutMode layout)
    {
        _layout = layout;
        var sizes = DataContext as MainWindowViewModel;
        if (layout == LayoutMode.Right)
        {
            DetailsInnerGrid.RowDefinitions = new RowDefinitions
            {
                new RowDefinition
                {
                    Height = new GridLength(Math.Max(LayoutLimits.RightFilesMinHeight, sizes?.RightFilesHeight ?? Settings.LayoutSettings.DefaultRightFilesHeight)),
                    MinHeight = LayoutLimits.RightFilesMinHeight,
                },
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition
                {
                    Height = new GridLength(1, GridUnitType.Star),
                    MinHeight = LayoutLimits.DiffMinHeight,
                },
            };
            DetailsInnerGrid.ColumnDefinitions = new ColumnDefinitions
            {
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
            };
            Grid.SetRow(FilesBorder, 0);
            Grid.SetColumn(FilesBorder, 0);
            FilesBorder.Classes.Set("lineBottom", true);
            FilesBorder.Classes.Set("lineRight", false);
            Grid.SetRow(FilesDiffSplitter, 1);
            Grid.SetColumn(FilesDiffSplitter, 0);
            FilesDiffSplitter.ResizeDirection = GridResizeDirection.Rows;
            FilesDiffSplitter.Width = double.NaN;
            FilesDiffSplitter.Height = LayoutLimits.SplitterSize;
            Grid.SetRow(DiffGrid, 2);
            Grid.SetColumn(DiffGrid, 0);
        }
        else
        {
            var filesWidth = Math.Max(
                LayoutLimits.FilesMinWidth,
                sizes?.FilesWidth ?? Settings.LayoutSettings.DefaultFilesWidth);
            DetailsInnerGrid.RowDefinitions = new RowDefinitions
            {
                new RowDefinition { Height = new GridLength(1, GridUnitType.Star) },
            };
            DetailsInnerGrid.ColumnDefinitions = new ColumnDefinitions
            {
                new ColumnDefinition
                {
                    Width = new GridLength(filesWidth),
                    MinWidth = LayoutLimits.FilesMinWidth,
                },
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition
                {
                    Width = new GridLength(1, GridUnitType.Star),
                    MinWidth = LayoutLimits.DiffMinWidth,
                },
            };
            Grid.SetRow(FilesBorder, 0);
            Grid.SetColumn(FilesBorder, 0);
            FilesBorder.Classes.Set("lineRight", true);
            FilesBorder.Classes.Set("lineBottom", false);
            Grid.SetRow(FilesDiffSplitter, 0);
            Grid.SetColumn(FilesDiffSplitter, 1);
            FilesDiffSplitter.ResizeDirection = GridResizeDirection.Columns;
            FilesDiffSplitter.Width = LayoutLimits.SplitterSize;
            FilesDiffSplitter.Height = double.NaN;
            Grid.SetRow(DiffGrid, 0);
            Grid.SetColumn(DiffGrid, 2);
        }

        FilesDiffSplitter.HorizontalAlignment = HorizontalAlignment.Stretch;
        FilesDiffSplitter.VerticalAlignment = VerticalAlignment.Stretch;
    }

    internal void ClampDetails()
    {
        var rows = DetailsInnerGrid.RowDefinitions;
        var columns = DetailsInnerGrid.ColumnDefinitions;
        if (rows.Count >= 3 && columns.Count == 1)
        {
            rows[2].MinHeight = LayoutLimits.DiffMinHeight;
            var available = DetailsInnerGrid.Bounds.Height;
            if (available <= 0)
            {
                return;
            }

            var splitter = rows[1].ActualHeight > 0 ? rows[1].ActualHeight : LayoutLimits.SplitterSize;
            var room = available - LayoutLimits.DiffMinHeight - splitter;
            var filesMinHeight = LayoutLimits.RightFilesMinHeight;
            if (_layout == LayoutMode.Right)
            {
                var needed = GetCommitDetailsHeight(GetCommitDetailsForm(room));
                filesMinHeight = Math.Min(needed, Math.Max(LayoutLimits.RightFilesMinHeight, room));
            }

            rows[0].MinHeight = filesMinHeight;
            var maxFiles = Math.Max(filesMinHeight, room);
            if (rows[0].Height.IsAbsolute && rows[0].Height.Value > maxFiles + 0.5)
            {
                rows[0].Height = new GridLength(maxFiles);
            }

            return;
        }

        if (columns.Count >= 3 && rows.Count == 1)
        {
            columns[0].MinWidth = LayoutLimits.FilesMinWidth;
            columns[2].MinWidth = LayoutLimits.DiffMinWidth;
            if (!columns[0].Width.IsAbsolute)
            {
                return;
            }

            var available = DetailsInnerGrid.Bounds.Width;
            if (available <= 0)
            {
                return;
            }

            var splitter = columns[1].ActualWidth > 0 ? columns[1].ActualWidth : LayoutLimits.SplitterSize;
            var maxFiles = Math.Max(
                LayoutLimits.FilesMinWidth,
                available - LayoutLimits.DiffMinWidth - splitter);
            var current = columns[0].Width.Value;
            var clamped = Math.Clamp(current, LayoutLimits.FilesMinWidth, maxFiles);
            if (Math.Abs(current - clamped) > 0.5)
            {
                columns[0].Width = new GridLength(clamped);
            }
        }
    }
}
