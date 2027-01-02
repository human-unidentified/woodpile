using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Model;

namespace Woodpile.App.Views;

public sealed class StashFileDialog : DialogBase
{
    public StashFileDialog(StashFileDialogRequest request)
        : base("Restore file from stash", new DialogSizing(640, 420, 480, 320, DialogResize.Both), request.Stash)
    {
        var list = new ListBox
        {
            ItemsSource = request.Files.Select(CreateRow).ToList(),
            Background = Brushes.Transparent,
            Padding = ScrollGutter,
        };
        list.Classes.Add("flat");
        list.ContainerPrepared += (_, e) =>
            AutomationProperties.SetName(e.Container, ToolTip.GetTip((Control)list.Items[e.Index]!) as string);
        AutomationProperties.SetName(list, "Files of the stash");
        var empty = new TextBlock
        {
            Text = "No files in this stash.",
            IsVisible = request.Files.Count == 0,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Classes = { "muted" },
        };
        SetBody(new Grid { Children = { list, empty } });

        StashFile? Selected() =>
            list.SelectedIndex >= 0 && list.SelectedIndex < request.Files.Count ? request.Files[list.SelectedIndex] : null;
        var restore = AddPrimaryButton("Restore", () => Close(Selected()));
        ToolTip.SetShowOnDisabled(restore, true);
        AddCancelButton("Cancel", () => Close(null), isDefault: false);

        void Update()
        {
            var file = Selected();
            restore.IsEnabled = file is not null && file.Status != FileChangeStatus.Deleted;
            ToolTip.SetTip(restore, file is null ? "Select a file first."
                : file.Status == FileChangeStatus.Deleted ? "This file is deleted in the stash."
                : null);
        }

        list.SelectionChanged += (_, _) => Update();
        Update();
        SetInitialFocus(list);
    }

    private static Grid CreateRow(StashFile file)
    {
        var status = file.Status switch
        {
            FileChangeStatus.Added or FileChangeStatus.Untracked => "New",
            FileChangeStatus.Deleted => "Deleted",
            _ => "Modified",
        };
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("80,*"),
            ColumnSpacing = UiTokens.Space(12),
            Children =
            {
                new TextBlock { Text = status, Classes = { "muted" } },
                new TextBlock { Text = file.Path, TextTrimming = TextTrimming.CharacterEllipsis, [Grid.ColumnProperty] = 1 },
            },
        };
        ToolTip.SetTip(grid, $"{status}: {file.Path}");
        return grid;
    }
}
