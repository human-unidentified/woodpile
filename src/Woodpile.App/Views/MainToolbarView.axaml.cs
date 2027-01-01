using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Woodpile.App.Views;

/// <summary>The toolbar of the window with the repository actions.</summary>
public sealed partial class MainToolbarView : Border
{
    public MainToolbarView()
    {
        InitializeComponent();
        SplitButtonMenu.Attach(PullButton, PullMenuButton);
    }

    protected override Type StyleKeyOverride => typeof(Border);

    internal MainWindow Owner { get; set; } = null!;

    internal void SetMenuGestures(KeyGesture? pull, KeyGesture? updateAll, KeyGesture? browse)
    {
        PullFlyoutItem.InputGesture = pull;
        UpdateAllFlyoutItem.InputGesture = updateAll;
        BrowseButton.OverflowGesture = browse;
    }

    private void OnShowChangesClick(object? sender, RoutedEventArgs e) => Owner.OnShowChangesClick(sender, e);

    private void OnPullClick(object? sender, RoutedEventArgs e) => Owner.OnPullClick(sender, e);

    private void OnUpdateAllClick(object? sender, RoutedEventArgs e) => Owner.OnUpdateAllClick(sender, e);

    private void OnFetchAllClick(object? sender, RoutedEventArgs e) => Owner.OnFetchAllClick(sender, e);

    private void OnPushClick(object? sender, RoutedEventArgs e) => Owner.OnPushClick(sender, e);

    private void OnFetchClick(object? sender, RoutedEventArgs e) => Owner.OnFetchClick(sender, e);

    private void OnBrowseFilesClick(object? sender, RoutedEventArgs e) => Owner.OnBrowseFilesClick(sender, e);

    private void OnCreateBranchClick(object? sender, RoutedEventArgs e) => Owner.OnCreateBranchClick(sender, e);

    private void OnMergeClick(object? sender, RoutedEventArgs e) => Owner.OnMergeClick(sender, e);

    private void OnStashClick(object? sender, RoutedEventArgs e) => Owner.OnStashClick(sender, e);

    private void OnCreateWorktreeClick(object? sender, RoutedEventArgs e) => Owner.OnCreateWorktreeClick(sender, e);

    private void OnCreateHeadTagClick(object? sender, RoutedEventArgs e) => Owner.OnCreateHeadTagClick(sender, e);

    private void OnDiscardToolbarClick(object? sender, RoutedEventArgs e) => Owner.OnDiscardToolbarClick(sender, e);

    private void OnRemoteClick(object? sender, RoutedEventArgs e) => Owner.OnRemoteClick(sender, e);

    private void OnOpenTerminalClick(object? sender, RoutedEventArgs e) => Owner.OnOpenTerminalClick(sender, e);

    private void OnOpenExplorerClick(object? sender, RoutedEventArgs e) => Owner.OnOpenExplorerClick(sender, e);

    private void OnSettingsClick(object? sender, RoutedEventArgs e) => Owner.OnSettingsClick(sender, e);
}
