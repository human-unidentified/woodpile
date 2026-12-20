using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace Woodpile.App.Views;

public sealed class FetchDialog : DialogBase
{
    public FetchDialog(bool fetchAllRemotes, bool prune, bool fetchAllTags, bool forceTags)
        : base("Fetch")
    {
        Width = 560;
        SizeToContent = SizeToContent.Height;
        CanResize = false;

        var allRemotesBox = new CheckBox { Content = "Fetch from all remotes", IsChecked = fetchAllRemotes };
        var pruneBox = new CheckBox { Content = "Prune tracking branches no longer present on remote(s)", IsChecked = prune };
        var allTagsBox = new CheckBox { Content = "Fetch all tags", IsChecked = fetchAllTags };
        var forceTagsBox = new CheckBox { Content = "Overwrite local tags (--force)", IsChecked = forceTags };

        SetBody(new StackPanel
        {
            Spacing = 10,
            Children =
            {
                allRemotesBox,
                pruneBox,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 20,
                    Children = { allTagsBox, forceTagsBox },
                },
            },
        });
        AddCancelButton("Cancel", () => Close(null));
        AddPrimaryButton("OK", () => Close(new FetchDialogResult(
            allRemotesBox.IsChecked == true,
            pruneBox.IsChecked == true,
            allTagsBox.IsChecked == true,
            forceTagsBox.IsChecked == true)));
    }
}
