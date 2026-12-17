using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Woodpile.App.ViewModels;
using Woodpile.Core.Ops;

namespace Woodpile.App.Views;

public sealed partial class MainWindow : Window
{
    private string _currentLayout = "Bottom";
    private bool _offDetailsOpen;
    private bool _sidebarOverlayOpen;

    public MainWindow()
    {
        InitializeComponent();
        Opened += async (_, _) =>
        {
            Title = $"Woodpile — {Program.StartupWatch.ElapsedMilliseconds} ms";
            if (DataContext is MainWindowViewModel viewModel)
            {
                await viewModel.InitializeAsync();
                ApplyLayout(viewModel.Layout);
                ApplySidebarMode(viewModel.SidebarMode);
                ApplyTheme(viewModel.Theme);
            }
        };
        Closing += (_, _) => SaveLayoutSizes();
    }

    private void SaveLayoutSizes()
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        var sidebarWidth = viewModel.SidebarWidth;
        if (viewModel.SidebarMode == "Pinned" && SidebarBorder.IsVisible && SidebarBorder.Bounds.Width > 80)
        {
            sidebarWidth = SidebarBorder.Bounds.Width;
        }

        var historyHeight = viewModel.HistoryHeight;
        if (_currentLayout == "Bottom" && MainContentGrid.RowDefinitions.Count >= 3)
        {
            historyHeight = MainContentGrid.RowDefinitions[2].ActualHeight;
        }

        var filesWidth = viewModel.FilesWidth;
        if (_currentLayout != "Right" && DetailsInnerGrid.ColumnDefinitions.Count >= 3 && FilesBorder.Bounds.Width > 80)
        {
            filesWidth = FilesBorder.Bounds.Width;
        }

        var rightDetailsWidth = viewModel.RightDetailsWidth;
        if (_currentLayout == "Right" && MainContentGrid.ColumnDefinitions.Count >= 3)
        {
            rightDetailsWidth = MainContentGrid.ColumnDefinitions[2].ActualWidth;
        }

        var rightFilesHeight = viewModel.RightFilesHeight;
        if (_currentLayout == "Right" && DetailsInnerGrid.RowDefinitions.Count >= 3)
        {
            rightFilesHeight = DetailsInnerGrid.RowDefinitions[0].ActualHeight;
        }

        viewModel.SaveLayoutSizes(sidebarWidth, historyHeight, filesWidth, rightDetailsWidth, rightFilesHeight);
    }

    private void OnCycleThemeClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        var next = viewModel.Theme switch
        {
            "System" => "Light",
            "Light" => "Dark",
            _ => "System",
        };
        viewModel.SetTheme(next);
        ApplyTheme(viewModel.Theme);
    }

    private static void ApplyTheme(string theme)
    {
        if (Application.Current is App app)
        {
            app.SetTheme(theme switch
            {
                "Light" => ThemeVariant.Light,
                "Dark" => ThemeVariant.Dark,
                _ => ThemeVariant.Default,
            });
        }
    }

    private void OnSidebarModeClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        var next = viewModel.SidebarMode switch
        {
            "Pinned" => "Collapsed",
            "Collapsed" => "AutoHide",
            _ => "Pinned",
        };
        viewModel.SetSidebarMode(next);
        ApplySidebarMode(viewModel.SidebarMode);
    }

    private void OnSidebarRevealClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        _sidebarOverlayOpen = !_sidebarOverlayOpen;
        ApplySidebarMode(viewModel.SidebarMode);
    }

    private void OnSidebarHoverEdgeEntered(object? sender, PointerEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.SidebarMode == "AutoHide")
        {
            _sidebarOverlayOpen = true;
            ApplySidebarMode(viewModel.SidebarMode);
        }
    }

    private void OnSidebarBackdropPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            _sidebarOverlayOpen = false;
            ApplySidebarMode(viewModel.SidebarMode);
        }
    }

    private void ApplySidebarMode(string mode)
    {
        if (mode == "Pinned")
        {
            _sidebarOverlayOpen = false;
            var sidebarWidth = (DataContext as MainWindowViewModel)?.SidebarWidth ?? 260;
            WorkspaceGrid.ColumnDefinitions = new ColumnDefinitions($"{sidebarWidth.ToString(System.Globalization.CultureInfo.InvariantCulture)},Auto,*");
            SidebarBorder.IsVisible = true;
            SidebarBorder.Width = double.NaN;
            SidebarBorder.HorizontalAlignment = HorizontalAlignment.Stretch;
            SidebarBorder.ZIndex = 0;
            Grid.SetColumn(SidebarBorder, 0);
            Grid.SetColumnSpan(SidebarBorder, 1);
            SidebarSplitter.IsVisible = true;
            Grid.SetColumn(SidebarSplitter, 1);
            Grid.SetColumn(MainContentGrid, 2);
            SidebarRevealButton.IsVisible = false;
            SidebarHoverEdge.IsVisible = false;
            SidebarOverlayBackdrop.IsVisible = false;
            return;
        }

        if (mode == "Collapsed")
        {
            WorkspaceGrid.ColumnDefinitions = new ColumnDefinitions("40,Auto,*");
            Grid.SetColumn(MainContentGrid, 2);
        }
        else
        {
            WorkspaceGrid.ColumnDefinitions = new ColumnDefinitions("*");
            Grid.SetColumn(MainContentGrid, 0);
        }

        SidebarSplitter.IsVisible = false;
        SidebarRevealButton.IsVisible = true;
        Grid.SetColumn(SidebarRevealButton, 0);
        SidebarHoverEdge.IsVisible = mode == "AutoHide";

        if (_sidebarOverlayOpen)
        {
            SidebarBorder.IsVisible = true;
            SidebarBorder.Width = 260;
            SidebarBorder.HorizontalAlignment = HorizontalAlignment.Left;
            SidebarBorder.ZIndex = 5;
            Grid.SetColumn(SidebarBorder, 0);
            Grid.SetColumnSpan(SidebarBorder, mode == "Collapsed" ? 3 : 1);
            SidebarOverlayBackdrop.IsVisible = true;
        }
        else
        {
            SidebarBorder.IsVisible = false;
            SidebarBorder.ZIndex = 0;
            SidebarOverlayBackdrop.IsVisible = false;
        }
    }

    private void OnHistoryHeaderLayoutUpdated(object? sender, EventArgs e)
    {
        if (DataContext is not MainWindowViewModel { ActiveTab: { } tab } || HistoryHeaderGrid.ColumnDefinitions.Count < 9)
        {
            return;
        }

        var columns = HistoryHeaderGrid.ColumnDefinitions;
        var widths = tab.HistoryColumns;
        UpdateColumnWidth(columns[0].ActualWidth, widths.GraphWidth, value => widths.GraphWidth = value, 60);
        UpdateColumnWidth(columns[4].ActualWidth, widths.AuthorWidth, value => widths.AuthorWidth = value, 40);
        UpdateColumnWidth(columns[6].ActualWidth, widths.DateWidth, value => widths.DateWidth = value, 40);
        UpdateColumnWidth(columns[8].ActualWidth, widths.CommitWidth, value => widths.CommitWidth = value, 40);
    }

    private static void UpdateColumnWidth(double actualWidth, GridLength current, Action<GridLength> setter, double minimum)
    {
        if (double.IsNaN(actualWidth) || actualWidth <= 0)
        {
            return;
        }

        var value = Math.Max(minimum, actualWidth);
        if (Math.Abs(current.Value - value) > 0.5)
        {
            setter(new GridLength(value));
        }
    }

    private void OnSetLayoutClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string layout } && DataContext is MainWindowViewModel viewModel)
        {
            viewModel.SetLayout(layout);
            ApplyLayout(viewModel.Layout);
        }
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        var modifier = PlatformModifier;
        if (e.KeyModifiers.HasFlag(modifier))
        {
            if (e.Key == Key.B && e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                ShowBranchPicker(BranchButton);
                e.Handled = true;
                return;
            }

            if (e.Key == Key.B && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                var next = viewModel.SidebarMode == "Pinned" ? "AutoHide" : "Pinned";
                viewModel.SetSidebarMode(next);
                ApplySidebarMode(viewModel.SidebarMode);
                e.Handled = true;
                return;
            }

            if (e.Key is Key.D1 or Key.NumPad1)
            {
                SwitchLayout(viewModel, "Bottom");
                e.Handled = true;
                return;
            }

            if (e.Key is Key.D2 or Key.NumPad2)
            {
                SwitchLayout(viewModel, "Right");
                e.Handled = true;
                return;
            }

            if (e.Key is Key.D3 or Key.NumPad3)
            {
                SwitchLayout(viewModel, "Off");
                e.Handled = true;
                return;
            }
        }

        if (e.Key == Key.Escape && _sidebarOverlayOpen)
        {
            _sidebarOverlayOpen = false;
            ApplySidebarMode(viewModel.SidebarMode);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && _currentLayout == "Off" && _offDetailsOpen)
        {
            _offDetailsOpen = false;
            ApplyLayout(_currentLayout);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && _currentLayout == "Off" && viewModel.ActiveTab?.SelectedCommit is not null)
        {
            _offDetailsOpen = true;
            ApplyLayout(_currentLayout);
            e.Handled = true;
        }
    }

    private void OnHistoryListDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_currentLayout == "Off"
            && DataContext is MainWindowViewModel viewModel
            && viewModel.ActiveTab?.SelectedCommit is not null)
        {
            _offDetailsOpen = true;
            ApplyLayout(_currentLayout);
        }
    }

    private static KeyModifiers PlatformModifier => OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    private void SwitchLayout(MainWindowViewModel viewModel, string layout)
    {
        viewModel.SetLayout(layout);
        ApplyLayout(viewModel.Layout);
    }

    private void ApplyLayout(string layout)
    {
        _currentLayout = layout;
        HistoryList.ItemTemplate = (IDataTemplate?)Resources[
            layout == "Right" ? "HistoryRowCompactTemplate" : "HistoryRowSingleTemplate"];

        var sizes = DataContext as MainWindowViewModel;
        var historyHeight = (sizes?.HistoryHeight ?? 220).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var rightDetailsWidth = (sizes?.RightDetailsWidth ?? 380).ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (layout == "Bottom")
        {
            _offDetailsOpen = false;
            MainContentGrid.RowDefinitions = new RowDefinitions($"*,Auto,{historyHeight}");
            MainContentGrid.ColumnDefinitions = new ColumnDefinitions("*");
            Grid.SetRow(HistoryGrid, 0);
            Grid.SetColumn(HistoryGrid, 0);
            HistoryDetailsSplitter.IsVisible = true;
            Grid.SetRow(HistoryDetailsSplitter, 1);
            Grid.SetColumn(HistoryDetailsSplitter, 0);
            ConfigureMainSplitter(columns: false);
            Grid.SetRow(DetailsBorder, 2);
            Grid.SetColumn(DetailsBorder, 0);
            DetailsBorder.IsVisible = true;
            DetailsBorder.ZIndex = 0;
            DetailsBorder.BorderThickness = new Thickness(0, 1, 0, 0);
            ConfigureDetails(horizontalSplit: false);
        }
        else if (layout == "Right")
        {
            _offDetailsOpen = false;
            MainContentGrid.RowDefinitions = new RowDefinitions("*");
            MainContentGrid.ColumnDefinitions = new ColumnDefinitions($"*,Auto,{rightDetailsWidth}");
            Grid.SetRow(HistoryGrid, 0);
            Grid.SetColumn(HistoryGrid, 0);
            HistoryDetailsSplitter.IsVisible = true;
            Grid.SetRow(HistoryDetailsSplitter, 0);
            Grid.SetColumn(HistoryDetailsSplitter, 1);
            ConfigureMainSplitter(columns: true);
            Grid.SetRow(DetailsBorder, 0);
            Grid.SetColumn(DetailsBorder, 2);
            DetailsBorder.IsVisible = true;
            DetailsBorder.ZIndex = 0;
            DetailsBorder.BorderThickness = new Thickness(0);
            ConfigureDetails(horizontalSplit: true);
        }
        else
        {
            MainContentGrid.RowDefinitions = new RowDefinitions("*");
            MainContentGrid.ColumnDefinitions = new ColumnDefinitions("*");
            Grid.SetRow(HistoryGrid, 0);
            Grid.SetColumn(HistoryGrid, 0);
            HistoryDetailsSplitter.IsVisible = false;
            Grid.SetRow(DetailsBorder, 0);
            Grid.SetColumn(DetailsBorder, 0);
            DetailsBorder.ZIndex = 1;
            DetailsBorder.IsVisible = _offDetailsOpen;
            DetailsBorder.BorderThickness = new Thickness(0);
            ConfigureDetails(horizontalSplit: false);
        }
    }

    private void ConfigureMainSplitter(bool columns)
    {
        HistoryDetailsSplitter.ResizeDirection = columns ? GridResizeDirection.Columns : GridResizeDirection.Rows;
        HistoryDetailsSplitter.Width = columns ? 4 : double.NaN;
        HistoryDetailsSplitter.Height = columns ? double.NaN : 4;
        HistoryDetailsSplitter.HorizontalAlignment = HorizontalAlignment.Stretch;
        HistoryDetailsSplitter.VerticalAlignment = VerticalAlignment.Stretch;
    }

    private void ConfigureDetails(bool horizontalSplit)
    {
        var sizes = DataContext as MainWindowViewModel;
        if (horizontalSplit)
        {
            var rightFilesHeight = (sizes?.RightFilesHeight ?? 170).ToString(System.Globalization.CultureInfo.InvariantCulture);
            DetailsInnerGrid.RowDefinitions = new RowDefinitions($"{rightFilesHeight},Auto,*");
            DetailsInnerGrid.ColumnDefinitions = new ColumnDefinitions("*");
            Grid.SetRow(FilesBorder, 0);
            Grid.SetColumn(FilesBorder, 0);
            FilesBorder.BorderThickness = new Thickness(0, 0, 0, 1);
            Grid.SetRow(FilesDiffSplitter, 1);
            Grid.SetColumn(FilesDiffSplitter, 0);
            FilesDiffSplitter.ResizeDirection = GridResizeDirection.Rows;
            FilesDiffSplitter.Width = double.NaN;
            FilesDiffSplitter.Height = 4;
            Grid.SetRow(DiffGrid, 2);
            Grid.SetColumn(DiffGrid, 0);
        }
        else
        {
            var filesWidth = (sizes?.FilesWidth ?? 320).ToString(System.Globalization.CultureInfo.InvariantCulture);
            DetailsInnerGrid.RowDefinitions = new RowDefinitions("*");
            DetailsInnerGrid.ColumnDefinitions = new ColumnDefinitions($"{filesWidth},Auto,*");
            Grid.SetRow(FilesBorder, 0);
            Grid.SetColumn(FilesBorder, 0);
            FilesBorder.BorderThickness = new Thickness(0, 0, 1, 0);
            Grid.SetRow(FilesDiffSplitter, 0);
            Grid.SetColumn(FilesDiffSplitter, 1);
            FilesDiffSplitter.ResizeDirection = GridResizeDirection.Columns;
            FilesDiffSplitter.Width = 4;
            FilesDiffSplitter.Height = double.NaN;
            Grid.SetRow(DiffGrid, 0);
            Grid.SetColumn(DiffGrid, 2);
        }

        FilesDiffSplitter.HorizontalAlignment = HorizontalAlignment.Stretch;
        FilesDiffSplitter.VerticalAlignment = VerticalAlignment.Stretch;
    }

    private async void OnOpenRepositoryClick(object? sender, RoutedEventArgs e)
    {
        var storageProvider = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storageProvider is null)
        {
            return;
        }

        var folders = await storageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Open repository",
            AllowMultiple = false,
        });

        if (folders.Count == 0)
        {
            return;
        }

        var path = folders[0].Path.LocalPath;
        if (DataContext is MainWindowViewModel viewModel)
        {
            await viewModel.OpenRepositoryAsync(path);
        }
    }

    private void OnCloseTabClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: RepoTabViewModel tab } && DataContext is MainWindowViewModel viewModel)
        {
            viewModel.CloseTab(tab);
        }
    }

    private async void OnShowCurrentBranchClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            await tab.SetHistoryScopeAsync(false);
        }
    }

    private async void OnShowAllBranchesClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            await tab.SetHistoryScopeAsync(true);
        }
    }

    private async void OnFetchClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            var error = await tab.FetchAsync();
            viewModel.StatusMessage = error ?? "Fetch complete.";
        }
    }

    private async void OnPullClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel || viewModel.ActiveTab is not { } tab)
        {
            return;
        }

        var error = await tab.PullAsync(PullStrategy.FastForwardOnly);
        if (error is null)
        {
            viewModel.StatusMessage = "Pull complete.";
            return;
        }

        if (error.Contains("fast-forward", StringComparison.OrdinalIgnoreCase)
            || error.Contains("diverg", StringComparison.OrdinalIgnoreCase)
            || error.Contains("need to specify", StringComparison.OrdinalIgnoreCase))
        {
            var choice = await new PullConflictDialog(error).ShowDialog<string?>(this);
            if (choice == "Merge")
            {
                error = await tab.PullAsync(PullStrategy.Merge);
            }
            else if (choice == "Rebase")
            {
                error = await tab.PullAsync(PullStrategy.Rebase);
            }
            else
            {
                return;
            }
        }

        viewModel.StatusMessage = error ?? "Pull complete.";
    }

    private async void OnPushClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            var error = await tab.PushAsync();
            viewModel.StatusMessage = error ?? "Push complete.";
        }
    }

    private async void OnOperationAbortClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            viewModel.StatusMessage = await tab.AbortOperationAsync() ?? "Operation aborted.";
        }
    }

    private async void OnOperationContinueClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            viewModel.StatusMessage = await tab.ContinueOperationAsync() ?? "Operation continued.";
        }
    }

    private async Task ResolveConflictAsync(string action)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab && SelectedConflictPath() is { } path)
        {
            viewModel.StatusMessage = await tab.ResolveConflictAsync(path, action) ?? "Conflict updated.";
        }
    }

    private string? SelectedConflictPath() => _contextConflict?.Path;

    private ConflictFileItem? _contextConflict;

    private async void OnConflictOursClick(object? sender, RoutedEventArgs e)
    {
        _contextConflict = (sender as Button)?.DataContext as ConflictFileItem;
        await ResolveConflictAsync("ours");
    }

    private async void OnConflictTheirsClick(object? sender, RoutedEventArgs e)
    {
        _contextConflict = (sender as Button)?.DataContext as ConflictFileItem;
        await ResolveConflictAsync("theirs");
    }

    private async void OnConflictResolveClick(object? sender, RoutedEventArgs e)
    {
        _contextConflict = (sender as Button)?.DataContext as ConflictFileItem;
        await ResolveConflictAsync("resolved");
    }

    private void OnConflictOpenEditorClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ConflictFileItem item }
            && DataContext is MainWindowViewModel viewModel
            && viewModel.ActiveTab is { } tab)
        {
            try
            {
                Process.Start(new ProcessStartInfo("code", $"\"{item.Path}\"")
                {
                    UseShellExecute = true,
                    WorkingDirectory = tab.RepoPath,
                });
            }
            catch (Exception exception)
            {
                viewModel.StatusMessage = $"Failed to open editor: {exception.Message}";
            }
        }
    }

    private void OnBranchContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Button { DataContext: BranchItem branch } button
            || string.IsNullOrEmpty(branch.Name)
            || DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab)
        {
            return;
        }

        e.Handled = true;
        var flyout = new MenuFlyout();
        void Add(string header, Func<Task<string?>> action)
        {
            var item = new MenuItem { Header = header };
            item.Click += async (_, _) =>
            {
                var error = await action();
                viewModel.StatusMessage = error ?? "Done.";
            };
            flyout.Items.Add(item);
        }

        if (!branch.IsCurrent)
        {
            Add("Checkout", () => viewModel.CheckoutBranchAsync(tab, branch.Name));
            Add("Merge into current", () => tab.MergeBranchAsync(branch.Name));
        }

        Add("Push", () => tab.PushBranchAsync(branch.Name));
        Add("Rename...", async () =>
        {
            var newName = await new TextPromptDialog("Rename branch", $"New name for '{branch.Name}':", branch.Name)
                .ShowDialog<string?>(this);
            return string.IsNullOrWhiteSpace(newName) ? null : await tab.RenameBranchAsync(branch.Name, newName);
        });
        Add("Delete", async () =>
        {
            if (branch.IsCurrent)
            {
                return "Cannot delete the current branch.";
            }

            var error = await tab.DeleteBranchAsync(branch.Name);
            if (!string.IsNullOrEmpty(error) && error.Contains("not fully merged", StringComparison.OrdinalIgnoreCase))
            {
                var force = await new ConfirmDialog(
                    "Force delete branch?",
                    $"Branch '{branch.Name}' is not fully merged. Delete it anyway?",
                    "Force delete").ShowDialog<bool>(this);
                if (force)
                {
                    return await tab.DeleteBranchAsync(branch.Name, force: true);
                }
            }

            return error;
        });
        Add("Copy name", async () =>
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is not null)
            {
                await clipboard.SetTextAsync(branch.Name);
            }

            return null;
        });
        flyout.ShowAt(button);
    }

    private void OnHistoryContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab
            || tab.SelectedCommit is not { } commit
            || sender is not Control control)
        {
            return;
        }

        e.Handled = true;
        var flyout = new MenuFlyout();
        void Add(string header, Func<Task<string?>> action)
        {
            var item = new MenuItem { Header = header };
            item.Click += async (_, _) => viewModel.StatusMessage = await action() ?? "Done.";
            flyout.Items.Add(item);
        }

        Add("Copy SHA", async () =>
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is not null)
            {
                await clipboard.SetTextAsync(commit.Sha);
            }

            return null;
        });
        Add("Create branch...", async () =>
        {
            await OpenCreateBranchDialogAsync(viewModel, tab);
            return null;
        });
        Add("Checkout detached", async () =>
        {
            var ok = await new ConfirmDialog("Checkout detached", $"Switch to detached HEAD at {commit.ShortSha}?", "Checkout")
                .ShowDialog<bool>(this);
            return ok ? await tab.CheckoutDetachedAsync(commit.Sha) : null;
        });
        Add("Cherry-pick", () => tab.CherryPickAsync(commit.Sha));
        Add("Revert", () => tab.RevertAsync(commit.Sha));
        Add("Reset soft", () => tab.ResetAsync(commit.Sha, ResetMode.Soft));
        Add("Reset mixed", () => tab.ResetAsync(commit.Sha, ResetMode.Mixed));
        Add("Reset hard...", async () =>
        {
            var ok = await new ConfirmDialog("Reset hard", $"Reset current branch and discard changes to {commit.ShortSha}?", "Reset hard")
                .ShowDialog<bool>(this);
            return ok ? await tab.ResetAsync(commit.Sha, ResetMode.Hard) : null;
        });
        flyout.ShowAt(control);
    }

    private async void OnRemoteClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel || viewModel.ActiveTab is not { } tab)
        {
            return;
        }

        try
        {
            var remoteUrl = await new Woodpile.Core.Ops.RemoteOps(tab.Session.Runner).ReadRemoteUrlAsync(tab.RepoPath);
            var webUrl = Woodpile.Core.Ops.RemoteOps.ToWebUrl(remoteUrl);
            if (string.IsNullOrEmpty(webUrl))
            {
                viewModel.StatusMessage = "No web remote URL found for this repository.";
                return;
            }

            Process.Start(new ProcessStartInfo(webUrl) { UseShellExecute = true });
            viewModel.StatusMessage = $"Opened remote: {webUrl}";
        }
        catch (Woodpile.Core.Git.GitException exception)
        {
            viewModel.StatusMessage = $"Failed to read remote: {exception.StandardError.Trim()}";
        }
    }

    private async void OnCreateBranchClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            await OpenCreateBranchDialogAsync(viewModel, tab);
        }
    }

    private void OnBranchPickerClick(object? sender, RoutedEventArgs e) => ShowBranchPicker(BranchButton);

    private void ShowBranchPicker(Button? button)
    {
        if (button is null
            || DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab)
        {
            return;
        }

        var entries = new List<BranchPickEntry>();
        foreach (var branch in tab.Branches)
        {
            if (branch.IsCurrent || string.IsNullOrEmpty(branch.Name))
            {
                continue;
            }

            var name = branch.Name;
            entries.Add(new BranchPickEntry(branch.Label.Trim(), async () =>
            {
                var error = await viewModel.CheckoutBranchAsync(tab, name);
                if (!string.IsNullOrEmpty(error))
                {
                    viewModel.StatusMessage = error;
                }
            }));
        }

        foreach (var remote in tab.RemoteBranches)
        {
            if (string.IsNullOrEmpty(remote.Sha))
            {
                continue;
            }

            var sha = remote.Sha;
            entries.Add(new BranchPickEntry($"Remote: {remote.Label.Trim()}", async () => await tab.SelectCommitByShaAsync(sha)));
        }

        entries.Add(new BranchPickEntry("New branch...", async () => await OpenCreateBranchDialogAsync(viewModel, tab)));
        entries.Add(new BranchPickEntry("New worktree...", () =>
        {
            viewModel.StatusMessage = "Worktree creation arrives in M5.";
            return Task.CompletedTask;
        }));

        var searchBox = new TextBox
        {
            PlaceholderText = "Search branches...",
            Margin = new Thickness(0, 0, 0, 6),
        };
        var listBox = new ListBox { MaxHeight = 300, MinWidth = 320 };
        var flyout = new Flyout
        {
            Content = new StackPanel
            {
                Children = { searchBox, listBox },
            },
        };

        void Refresh(string? filter)
        {
            var text = filter?.Trim() ?? string.Empty;
            listBox.ItemsSource = entries
                .Where(entry => text.Length == 0 || entry.Display.Contains(text, StringComparison.OrdinalIgnoreCase))
                .Select(entry => entry.Display)
                .ToList();
        }

        searchBox.TextChanged += (_, _) => Refresh(searchBox.Text);
        listBox.SelectionChanged += async (_, _) =>
        {
            if (listBox.SelectedItem is not string display)
            {
                return;
            }

            var entry = entries.FirstOrDefault(candidate => candidate.Display == display);
            if (entry is null)
            {
                return;
            }

            flyout.Hide();
            await entry.Action();
        };

        Refresh(string.Empty);
        flyout.ShowAt(button);
    }

    private sealed record BranchPickEntry(string Display, Func<Task> Action);

    private async Task OpenCreateBranchDialogAsync(MainWindowViewModel viewModel, RepoTabViewModel tab)
    {
        var selected = tab.SelectedCommit;
        var dialog = new BranchDialog(selected?.ShortSha);
        var result = await dialog.ShowDialog<BranchDialogResult?>(this);
        if (result is null || string.IsNullOrWhiteSpace(result.Name))
        {
            return;
        }

        var startPoint = result.UseSelectedCommit ? selected?.Sha : null;
        var error = await viewModel.CreateBranchAsync(tab, result.Name, result.Checkout, startPoint);
        if (!string.IsNullOrEmpty(error))
        {
            viewModel.StatusMessage = error;
        }
    }

    private void OnSidebarFilterChanged(object? sender, TextChangedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { ActiveTab: { } tab } && sender is TextBox box)
        {
            tab.SetSidebarFilter(box.Text);
        }
    }

    private async void OnParentClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { ActiveTab: { } tab }
            && sender is Button { DataContext: SidebarRefItem item }
            && !string.IsNullOrEmpty(item.Sha))
        {
            await tab.SelectCommitByShaAsync(item.Sha);
        }
    }

    private async void OnSidebarRefClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { ActiveTab: { } tab }
            && sender is Button { DataContext: SidebarRefItem item }
            && !string.IsNullOrEmpty(item.Sha))
        {
            await tab.SelectCommitByShaAsync(item.Sha);
        }
    }

    private async void OnBranchClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab
            || sender is not Button { DataContext: BranchItem branch }
            || branch.IsCurrent
            || string.IsNullOrEmpty(branch.Name))
        {
            return;
        }

        var error = await viewModel.CheckoutBranchAsync(tab, branch.Name);
        if (!string.IsNullOrEmpty(error))
        {
            viewModel.StatusMessage = error;
        }
    }

    private async void OnCopyShaClick(object? sender, RoutedEventArgs e)
    {
        var sha = (DataContext as MainWindowViewModel)?.ActiveTab?.SelectedCommit?.Sha;
        if (string.IsNullOrEmpty(sha))
        {
            return;
        }

        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is not null)
        {
            await clipboard.SetTextAsync(sha);
        }
    }

    private async void OnRecentRepositorySelected(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is not ListBox { SelectedItem: string path } listBox)
        {
            return;
        }

        listBox.SelectedItem = null;
        if (DataContext is MainWindowViewModel viewModel)
        {
            await viewModel.OpenRepositoryAsync(path);
        }
    }
}
