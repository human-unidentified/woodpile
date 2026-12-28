using Avalonia;
using Avalonia.Controls;
using Woodpile.App.ViewModels.Dialogs;

namespace Woodpile.App.Views;

public sealed class FetchDialog : DialogBase
{
    public FetchDialog(bool fetchAllRemotes, bool prune, bool fetchAllTags, bool forceTags)
        : base("Fetch", DialogSize.Medium)
    {
        var allRemotesBox = Option(
            "Fetch from all remotes",
            "Fetches from every configured remote (git fetch --all).",
            fetchAllRemotes,
            "Fetches from every configured remote (git fetch --all).");
        var pruneBox = Option(
            "Prune tracking branches that no longer exist on the remote",
            "Removes remote-tracking branches that no longer exist on the remote (git fetch --prune).",
            prune,
            "Removes local copies of remote branches that no longer exist on the remote (git fetch --prune). Your local branches are not touched.");
        var allTagsBox = Option(
            "Fetch all tags",
            "Fetches all tags from the remote (git fetch --tags).",
            fetchAllTags,
            "Fetches all tags from the remote (git fetch --tags).");
        var forceTagsBox = Option(
            "Overwrite local tags (--force)",
            "Local tags that differ from the remote are replaced.",
            forceTags,
            "Replaces a local tag when the remote tag with the same name points to another commit.");

        SetBody(Options(allRemotesBox, pruneBox, allTagsBox, forceTagsBox));
        AddCancelButton("Cancel", () => Close(null));
        AddPrimaryButton("Fetch", () => Close(new FetchDialogResult(
            allRemotesBox.IsChecked == true,
            pruneBox.IsChecked == true,
            allTagsBox.IsChecked == true,
            forceTagsBox.IsChecked == true)));
    }
}
