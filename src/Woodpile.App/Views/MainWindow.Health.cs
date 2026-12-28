using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public partial class MainWindow
{
    private const string CommitGraphDocumentationUrl = "https://git-scm.com/docs/git-commit-graph";
    private const string FsmonitorDocumentationUrl =
        "https://git-scm.com/docs/git-config#Documentation/git-config.txt-corefsmonitor";

    private void OnCommitGraphStatusClick(object? sender, RoutedEventArgs e) =>
        ShowOptimizeFlyout(
            sender,
            "File history and blame can be faster in this repository.",
            CommitGraphDocumentationUrl);

    private void OnFsmonitorStatusClick(object? sender, RoutedEventArgs e) =>
        ShowOptimizeFlyout(
            sender,
            "Git status can be faster with the file system monitor.",
            FsmonitorDocumentationUrl);

    private void ShowOptimizeFlyout(object? sender, string summary, string documentationUrl)
    {
        if (sender is not Button anchor || DataContext is not MainWindowViewModel { ActiveTab: { } tab })
        {
            return;
        }

        var flyout = new Flyout { Placement = PlacementMode.TopEdgeAlignedRight };

        var optimize = new Button { Content = "Optimize", Classes = { "primary" } };
        optimize.Click += (_, args) =>
        {
            flyout.Hide();
            OnOptimizeRepositoryClick(this, args);
        };

        var learnMore = new Button { Content = "Learn more", Classes = { "flat", "link" } };
        learnMore.HorizontalAlignment = HorizontalAlignment.Left;
        learnMore.Click += async (_, _) =>
        {
            flyout.Hide();
            await RunShellActionAsync("Open documentation", () => _platformShell.OpenUrl(documentationUrl));
        };

        flyout.Content = new StackPanel
        {
            Spacing = UiTokens.Space(8),
            MaxWidth = UiTokens.Size("WpFormFieldMaxWidth"),
            Children =
            {
                new TextBlock { Text = summary, Classes = { "body" }, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = "Optimize runs these commands:", Classes = { "caption", "muted" } },
                new TextBlock
                {
                    Text = string.Join('\n', tab.Health.OptimizeCommands),
                    Classes = { "mono", "meta" },
                    TextWrapping = TextWrapping.Wrap,
                },
                new TextBlock
                {
                    Text = "May take a few minutes on a large repository.",
                    Classes = { "caption", "muted" },
                    TextWrapping = TextWrapping.Wrap,
                },
                new DockPanel
                {
                    LastChildFill = false,
                    Children = { learnMore, optimize },
                },
            },
        };
        DockPanel.SetDock(learnMore, Dock.Left);
        DockPanel.SetDock(optimize, Dock.Right);
        flyout.ShowAt(anchor);
    }
}
