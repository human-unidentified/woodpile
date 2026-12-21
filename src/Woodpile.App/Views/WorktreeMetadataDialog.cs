using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Woodpile.Core.Model;

namespace Woodpile.App.Views;

public sealed class WorktreeMetadataDialog : DialogBase
{
    public WorktreeMetadataDialog(WorktreeMetadata current)
        : base("Worktree labels", new DialogSizing(520, null, 520, null, DialogResize.Both))
    {
        var agentBox = new TextBox { Text = current.Agent, PlaceholderText = "agent-1" };
        var taskBox = new TextBox { Text = current.Task, PlaceholderText = "Fix the login form" };
        var noteBox = new TextBox
        {
            Text = current.Note,
            PlaceholderText = "Waiting for review",
            AcceptsReturn = true,
            MinHeight = 70,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
        };
        var statusBox = new TextBox { Text = current.Status, PlaceholderText = "Running tests" };

        SetBody(FormRows(
            2,
            Labeled("Agent", agentBox, "Optional agent name stored in the worktree labels."),
            Labeled("Task", taskBox, "Optional task description stored in the worktree labels."),
            LabeledFill("Note", noteBox, "Optional free-form note stored in the worktree labels."),
            Labeled("Status", statusBox, "Short status message shown for the worktree.")));
        AddCancelButton("Cancel", () => Close(null));
        AddPrimaryButton("Save", () =>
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
        });
    }
}
