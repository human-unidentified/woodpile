using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Woodpile.Core.Model;

namespace Woodpile.App.Views;

public sealed class WorktreeMetadataDialog : Window
{
    public WorktreeMetadataDialog(WorktreeMetadata current)
    {
        Title = "Worktree labels";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var agentBox = new TextBox { Text = current.Agent, PlaceholderText = "Agent name" };
        var taskBox = new TextBox { Text = current.Task, PlaceholderText = "Task description" };
        var noteBox = new TextBox
        {
            Text = current.Note,
            PlaceholderText = "Note",
            AcceptsReturn = true,
            Height = 70,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
        };
        var statusBox = new TextBox { Text = current.Status, PlaceholderText = "Agent status message" };

        var saveButton = new Button { Content = "Save", IsDefault = true };
        var cancelButton = new Button { Content = "Cancel", IsCancel = true };
        saveButton.Click += (_, _) =>
        {
            var status = statusBox.Text?.Trim() ?? string.Empty;
            var previousStatus = current.Status.Trim();
            var statusAt = string.Equals(status, previousStatus, StringComparison.Ordinal)
                ? current.StatusAt
                : status.Length == 0
                    ? string.Empty
                    : DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            Close(new WorktreeMetadata
            {
                Agent = agentBox.Text?.Trim() ?? string.Empty,
                Task = taskBox.Text?.Trim() ?? string.Empty,
                Note = noteBox.Text ?? string.Empty,
                Status = status,
                StatusAt = statusAt,
                CreatedAt = current.CreatedAt,
            });
        };
        cancelButton.Click += (_, _) => Close(null);

        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = "Agent" },
                agentBox,
                new TextBlock { Text = "Task" },
                taskBox,
                new TextBlock { Text = "Note" },
                noteBox,
                new TextBlock { Text = "Status" },
                statusBox,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Margin = new Thickness(0, 8, 0, 0),
                    Children = { cancelButton, saveButton },
                },
            },
        };
    }
}
