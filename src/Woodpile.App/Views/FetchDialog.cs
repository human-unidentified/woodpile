using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Woodpile.App.Views;

public sealed class FetchDialog : Window
{
    public FetchDialog(bool fetchAllRemotes, bool prune, bool fetchAllTags, bool forceTags)
    {
        Title = "Fetch";
        Width = 560;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var allRemotesBox = new CheckBox { Content = "Fetch from all remotes", IsChecked = fetchAllRemotes };
        var pruneBox = new CheckBox { Content = "Prune tracking branches no longer present on remote(s)", IsChecked = prune };
        var allTagsBox = new CheckBox { Content = "Fetch all tags", IsChecked = fetchAllTags };
        var forceTagsBox = new CheckBox { Content = "Overwrite Local Tags (--force)", IsChecked = forceTags };

        var ok = new Button { Content = "OK", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        ok.Click += (_, _) => Close(new FetchDialogResult(
            allRemotesBox.IsChecked == true,
            pruneBox.IsChecked == true,
            allTagsBox.IsChecked == true,
            forceTagsBox.IsChecked == true));
        cancel.Click += (_, _) => Close(null);

        Content = new StackPanel
        {
            Margin = new Thickness(12),
            Spacing = 10,
            Children =
            {
                new Border
                {
                    Background = new SolidColorBrush(Color.Parse("#808080")),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(8),
                    Child = new TextBlock
                    {
                        Text = "Fetch",
                        Foreground = Brushes.White,
                        FontWeight = FontWeight.SemiBold,
                        HorizontalAlignment = HorizontalAlignment.Center,
                    },
                },
                allRemotesBox,
                pruneBox,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 20,
                    Children = { allTagsBox, forceTagsBox },
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Margin = new Thickness(0, 8, 0, 0),
                    Children = { ok, cancel },
                },
            },
        };
    }
}
