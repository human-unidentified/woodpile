using System.Globalization;
using Avalonia.Controls;
using Avalonia.Media;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Ops;

namespace Woodpile.App.Views;

public sealed class DiscardCopiesDialog : DialogBase
{
    public DiscardCopiesDialog(DiscardCopiesDialogRequest request)
        : base("Discard copies", new DialogSizing(880, 420, 640, 320, DialogResize.Both))
    {
        var copies = request.Copies;
        var list = new ListBox
        {
            ItemsSource = copies.Select((copy, index) => CreateRow(copy, request.States[index])).ToList(),
            Background = Brushes.Transparent,
            Padding = ScrollGutter,
        };
        list.Classes.Add("flat");
        SetBody(list);

        void CloseWith(DiscardCopyActionKind kind)
        {
            if (list.SelectedIndex >= 0 && list.SelectedIndex < copies.Count)
            {
                Close(new DiscardCopiesDialogResult(kind, copies[list.SelectedIndex]));
            }
        }

        var compare = AddButton("Compare", () => CloseWith(DiscardCopyActionKind.Compare), DialogButtonKind.Outline);
        var restore = AddButton("Restore", () => CloseWith(DiscardCopyActionKind.Restore), DialogButtonKind.Outline);
        var delete = AddDangerButton("Delete", () => CloseWith(DiscardCopyActionKind.Delete));
        AddCancelButton("Close", () => Close(null), isDefault: true);
        compare.IsEnabled = restore.IsEnabled = delete.IsEnabled = false;
        ToolTip.SetShowOnDisabled(compare, true);
        ToolTip.SetShowOnDisabled(restore, true);

        list.SelectionChanged += (_, _) =>
        {
            var index = list.SelectedIndex;
            var selected = index >= 0 && index < copies.Count;
            var copy = selected ? copies[index] : null;
            var state = selected ? request.States[index] : DiscardCopyState.Unknown;
            delete.IsEnabled = selected;
            compare.IsEnabled = state == DiscardCopyState.Different;
            restore.IsEnabled = copy is { IsLink: false } && state != DiscardCopyState.Same;
            ToolTip.SetTip(compare, compare.IsEnabled ? "Shows the differences. Nothing changes." : "There are not two different files to compare.");
            ToolTip.SetTip(restore, copy is null ? null : RestoreHint(copy, state));
        };
    }

    private static string RestoreHint(DiscardCopy copy, DiscardCopyState state) =>
        copy.IsLink ? "The copy holds only the target of a symbolic link."
        : state == DiscardCopyState.Same ? "The file has the same content."
        : copy.RelativePath is null ? "Writes the copy to the repository folder. It writes over nothing. The copy stays."
        : state == DiscardCopyState.Missing ? "Writes the file back. The copy stays."
        : "Writes the copy as a new file next to the file, which does not change. The copy stays.";

    private static string StateText(DiscardCopy copy, DiscardCopyState state) => state switch
    {
        DiscardCopyState.Missing => "File is missing",
        DiscardCopyState.Same => "Same as the file",
        DiscardCopyState.Different => "Differs from the file",
        _ when copy.IsLink => "Link target",
        _ when copy.RelativePath is null => "Folder unknown",
        _ => "Cannot compare",
    };

    private static Control CreateRow(DiscardCopy copy, DiscardCopyState state)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("150,180,*"),
            ColumnSpacing = UiTokens.Space(12),
        };
        var date = new TextBlock { Text = copy.CreatedAt.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) };
        var status = new TextBlock { Text = StateText(copy, state), TextTrimming = TextTrimming.CharacterEllipsis };
        var path = new TextBlock { Text = copy.Name, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(status, 1);
        Grid.SetColumn(path, 2);
        grid.Children.Add(date);
        grid.Children.Add(status);
        grid.Children.Add(path);
        ToolTip.SetTip(grid, $"{copy.Name}\nCopy: {copy.CopyPath}");
        return grid;
    }
}
