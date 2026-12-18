using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Woodpile.App.Views;

public sealed class DeleteWorktreeDialog : Window
{
    public DeleteWorktreeDialog(
        string name,
        string path,
        int changesCount,
        string? branchName,
        bool branchMerged,
        string baseBranch)
    {
        Title = "Delete worktree";
        Width = 500;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var dirty = changesCount > 0;
        var forceBox = new CheckBox
        {
            Content = dirty
                ? $"Delete anyway (discard {FormatChanges(changesCount)})"
                : "Delete anyway (--force)",
            IsVisible = dirty,
            IsChecked = false,
        };
        var hasBranch = !string.IsNullOrWhiteSpace(branchName);
        var branchBox = new CheckBox
        {
            Content = hasBranch ? $"Delete branch '{branchName}' too" : "Delete branch too",
            IsVisible = hasBranch && branchMerged,
            IsChecked = false,
        };
        var branchNote = new TextBlock
        {
            Text = hasBranch && !branchMerged
                ? $"Branch '{branchName}' is not merged into '{baseBranch}' and will be kept."
                : string.Empty,
            IsVisible = hasBranch && !branchMerged,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.Parse("#B45309")),
            FontSize = 11,
        };

        var deleteButton = new Button
        {
            Content = "Delete",
            IsDefault = true,
            IsEnabled = !dirty,
        };
        forceBox.IsCheckedChanged += (_, _) => deleteButton.IsEnabled = !dirty || forceBox.IsChecked == true;
        var cancelButton = new Button { Content = "Cancel", IsCancel = true };
        deleteButton.Click += (_, _) => Close(new DeleteWorktreeDialogResult(
            forceBox.IsChecked == true,
            branchBox.IsChecked == true));
        cancelButton.Click += (_, _) => Close(null);

        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 10,
            Children =
            {
                new TextBlock
                {
                    Text = $"Delete worktree '{name}'?",
                    FontSize = 14,
                    FontWeight = FontWeight.SemiBold,
                },
                new TextBlock
                {
                    Text = path,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 11,
                    Foreground = new SolidColorBrush(Color.Parse("#6B7280")),
                },
                new TextBlock
                {
                    Text = dirty
                        ? $"This worktree has {FormatChanges(changesCount)}."
                        : "This worktree has no local changes.",
                    TextWrapping = TextWrapping.Wrap,
                },
                forceBox,
                branchBox,
                branchNote,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Margin = new Thickness(0, 8, 0, 0),
                    Children = { cancelButton, deleteButton },
                },
            },
        };
    }

    private static string FormatChanges(int count) => count == 1 ? "1 changed file" : $"{count} changed files";
}
