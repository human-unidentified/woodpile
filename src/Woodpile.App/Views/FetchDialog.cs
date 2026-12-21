using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Woodpile.App.Views;

public sealed class FetchDialog : DialogBase
{
    public FetchDialog(bool fetchAllRemotes, bool prune, bool fetchAllTags, bool forceTags)
        : base("Fetch", DialogSize.Medium)
    {
        var allRemotesBox = CreateCheckBox(
            "Fetch from all remotes",
            "Fetches from every configured remote (git fetch --all).",
            fetchAllRemotes,
            "Fetches from every configured remote (git fetch --all).");
        var pruneBox = CreateCheckBox(
            "Prune tracking branches no longer present on remote(s)",
            "Removes remote-tracking branches that no longer exist on the remote (git fetch --prune).",
            prune,
            "Removes local copies of remote branches that no longer exist on the remote (git fetch --prune). Your local branches are not touched.");
        var allTagsBox = CreateCheckBox(
            "Fetch all tags",
            "Fetches all tags from the remote (git fetch --tags).",
            fetchAllTags,
            "Fetches all tags from the remote (git fetch --tags).");
        var forceTagsBox = CreateCheckBox(
            "Overwrite local tags (--force)",
            "Local tags that differ from the remote are replaced.",
            forceTags,
            "Replaces a local tag when the remote tag with the same name points to another commit.");

        SetBody(new StackPanel
        {
            Spacing = 12,
            Children =
            {
                allRemotesBox,
                pruneBox,
                allTagsBox,
                forceTagsBox,
            },
        });
        AddCancelButton("Cancel", () => Close(null));
        AddPrimaryButton("OK", () => Close(new FetchDialogResult(
            allRemotesBox.IsChecked == true,
            pruneBox.IsChecked == true,
            allTagsBox.IsChecked == true,
            forceTagsBox.IsChecked == true)));
    }

    private static CheckBox CreateCheckBox(string label, string hint, bool isChecked, string tooltip)
    {
        var content = new StackPanel { Spacing = 2 };
        content.Children.Add(new TextBlock
        {
            Text = label,
            TextWrapping = TextWrapping.Wrap,
        });
        content.Children.Add(new TextBlock
        {
            Text = hint,
            FontSize = ResourceDouble("UiFont11", 11),
            Foreground = ResourceBrush("WpMutedBrush"),
            TextWrapping = TextWrapping.Wrap,
        });
        return WithHint(new CheckBox
        {
            Content = content,
            IsChecked = isChecked,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalContentAlignment = VerticalAlignment.Top,
            Classes = { "opt" },
        }, tooltip);
    }
}
