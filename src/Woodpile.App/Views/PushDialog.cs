using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed class PushDialog : DialogBase
{
    public PushDialog(
        IReadOnlyList<RemoteItem> remotes,
        string localBranch,
        string remoteBranch,
        string selectedRemote,
        bool track,
        bool pushAllTags,
        int? ahead = null)
        : base("Push", DialogSize.Medium)
    {
        SetContext(
            "Push",
            localBranch,
            ahead is > 0 ? $" \u00B7 {ahead} {(ahead == 1 ? "commit" : "commits")}" : null);

        var remoteNames = remotes.Select(remote => remote.Name).ToList();
        var remoteCombo = new ComboBox
        {
            ItemsSource = remoteNames,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var remoteBranchBox = new TextBox
        {
            Text = remoteBranch,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var urlText = Hint(string.Empty);
        urlText.TextWrapping = TextWrapping.NoWrap;
        urlText.TextTrimming = TextTrimming.CharacterEllipsis;

        void UpdateUrl()
        {
            var selected = remoteCombo.SelectedItem as string;
            var url = remotes.FirstOrDefault(remote => remote.Name == selected)?.Url ?? string.Empty;
            urlText.Text = url;
            ToolTip.SetTip(urlText, url.Length > 0 ? url : null);
        }

        remoteCombo.SelectedItem = remoteNames.Contains(selectedRemote, StringComparer.Ordinal)
            ? selectedRemote
            : remoteNames.FirstOrDefault();
        remoteCombo.SelectionChanged += (_, _) => UpdateUrl();
        UpdateUrl();

        var fieldRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("160,*"),
            ColumnSpacing = 16,
        };
        fieldRow.Children.Add(Labeled(
            "Remote",
            remoteCombo,
            "Remote repository to push to (git push <remote> <branch>)."));
        var branchColumn = Labeled(
            "Remote branch",
            remoteBranchBox,
            "Name of the branch on the remote (git push <remote> <local>:<remote-branch>).");
        Grid.SetColumn(branchColumn, 1);
        fieldRow.Children.Add(branchColumn);
        var fields = new StackPanel
        {
            Spacing = 8,
            Children = { fieldRow, urlText },
        };

        var trackCheck = Option(
            "Track this remote branch",
            "Sets upstream, so Pull and the \u2191\u2193 counters work.",
            track,
            "Sets the remote branch as upstream of the local branch (git push -u).");
        var allTagsCheck = Option(
            "Push all tags",
            null,
            pushAllTags,
            "Pushes all tags to the remote (git push --tags).");
        var forceCheck = Option(
            "Force push",
            "Uses --force-with-lease: stops if the remote has commits you did not fetch.",
            false,
            "Overwrites the remote branch. Uses --force-with-lease --force-if-includes: stops if the remote has commits you did not fetch.");

        var warningText = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Foreground = ResourceBrush("WpTextBrush"),
        };
        var warningIcon = new Border
        {
            Width = 20,
            Height = 20,
            CornerRadius = new CornerRadius(10),
            Background = ResourceBrush("WpWarnBrush"),
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock
            {
                Text = "!",
                FontSize = ResourceDouble("UiFont12", 12),
                FontWeight = FontWeight.Bold,
                Foreground = ResourceBrush("WpWarnBgBrush"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        var warningGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 12,
            Children = { warningIcon },
        };
        Grid.SetColumn(warningText, 1);
        warningGrid.Children.Add(warningText);
        var forceBanner = new Border
        {
            Background = ResourceBrush("WpWarnBgBrush"),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(12),
            IsVisible = false,
            Child = warningGrid,
        };

        void UpdateWarning()
        {
            var target = $"{remoteCombo.SelectedItem as string}/{remoteBranchBox.Text?.Trim()}";
            warningText.Inlines = new InlineCollection
            {
                new Run("Force push replaces the history of "),
                new Run(target) { FontWeight = FontWeight.SemiBold },
                new Run(". Other people who use this branch must reset to it."),
            };
        }

        remoteCombo.SelectionChanged += (_, _) => UpdateWarning();
        remoteBranchBox.TextChanged += (_, _) => UpdateWarning();
        UpdateWarning();

        SetBody(new StackPanel
        {
            Spacing = 24,
            Children = { fields, Options(trackCheck, allTagsCheck, forceCheck), forceBanner },
        });

        var cancelButton = AddCancelButton("Cancel", () => Close(null));
        var pushButton = AddPrimaryButton("Push", () => Close(new PushDialogResult(
            remoteCombo.SelectedItem as string ?? string.Empty,
            localBranch,
            string.IsNullOrWhiteSpace(remoteBranchBox.Text) ? localBranch : remoteBranchBox.Text!.Trim(),
            trackCheck.IsChecked == true,
            allTagsCheck.IsChecked == true,
            forceCheck.IsChecked == true)));

        void UpdateForceState()
        {
            var force = forceCheck.IsChecked == true;
            forceBanner.IsVisible = force;
            pushButton.Content = force ? "Force push" : "Push";
            pushButton.IsDefault = !force;
            cancelButton.IsDefault = force;
            SetClass(pushButton, "primary", !force);
            SetClass(pushButton, "danger", force);
        }

        forceCheck.IsCheckedChanged += (_, _) => UpdateForceState();
        UpdateForceState();
    }

    private static void SetClass(Button button, string name, bool enabled)
    {
        if (enabled)
        {
            if (!button.Classes.Contains(name))
            {
                button.Classes.Add(name);
            }
        }
        else
        {
            button.Classes.Remove(name);
        }
    }
}
