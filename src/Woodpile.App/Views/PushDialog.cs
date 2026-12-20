using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed class PushDialog : DialogBase
{
    public PushDialog(
        string repoTitle,
        IReadOnlyList<RemoteItem> remotes,
        string localBranch,
        string remoteBranch,
        string selectedRemote,
        bool track,
        bool pushAllTags,
        int? ahead = null)
        : base($"Push : {repoTitle}", DialogSize.Medium)
    {
        var remoteNames = remotes.Select(remote => remote.Name).ToList();
        var remoteCombo = new ComboBox
        {
            ItemsSource = remoteNames,
            Width = 150,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        var urlText = new TextBlock
        {
            Foreground = ResourceBrush("WpMutedBrush"),
            FontFamily = Mono,
            FontSize = ResourceDouble("UiFont11", 11),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var remoteRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 8,
        };
        remoteRow.Children.Add(remoteCombo);
        Grid.SetColumn(urlText, 1);
        remoteRow.Children.Add(urlText);

        void UpdateUrl()
        {
            var selected = remoteCombo.SelectedItem as string;
            var url = remotes.FirstOrDefault(remote => remote.Name == selected)?.Url ?? string.Empty;
            urlText.Text = url;
            if (url.Length > 0)
            {
                ToolTip.SetTip(urlText, url);
            }
        }

        remoteCombo.SelectedItem = remoteNames.Contains(selectedRemote, StringComparer.Ordinal)
            ? selectedRemote
            : remoteNames.FirstOrDefault();
        remoteCombo.SelectionChanged += (_, _) => UpdateUrl();
        UpdateUrl();

        var localText = new TextBlock
        {
            Text = localBranch,
            FontFamily = Mono,
            FontSize = ResourceDouble("UiFont12", 12),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var arrowText = new TextBlock
        {
            Text = "\u2192",
            Foreground = ResourceBrush("WpMutedBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var remoteBranchBox = new TextBox
        {
            Text = remoteBranch,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var branchRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,*"),
            ColumnSpacing = 8,
        };
        branchRow.Children.Add(localText);
        Grid.SetColumn(arrowText, 1);
        branchRow.Children.Add(arrowText);
        Grid.SetColumn(remoteBranchBox, 2);
        branchRow.Children.Add(remoteBranchBox);

        var trackCheck = CreateCheckBox(
            "Track this remote branch",
            "Sets upstream, so Pull and the \u2191\u2193 counters work.",
            track,
            "Sets the remote branch as upstream of the local branch (git push -u).");
        var allTagsCheck = CreateCheckBox(
            "Push all tags",
            null,
            pushAllTags,
            "Pushes all tags to the remote (git push --tags).");
        var forceCheck = CreateCheckBox(
            "Force push",
            "Uses --force-with-lease: fails if the remote has commits you have not fetched.",
            false,
            "Overwrites the remote branch. Uses --force-with-lease --force-if-includes: stops if the remote has commits you did not fetch.",
            ResourceBrush("WpDangerBrush"));

        var warningIcon = new TextBlock
        {
            Text = "!",
            FontWeight = FontWeight.SemiBold,
            Foreground = ResourceBrush("WpWarnBrush"),
            VerticalAlignment = VerticalAlignment.Top,
        };
        var warningText = new TextBlock
        {
            Text = "Force push replaces the remote branch history. Other people who use this branch must reset to it.",
            Foreground = ResourceBrush("WpTextBrush"),
            TextWrapping = TextWrapping.Wrap,
        };
        var warningGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 8,
        };
        warningGrid.Children.Add(warningIcon);
        Grid.SetColumn(warningText, 1);
        warningGrid.Children.Add(warningText);
        var forceBanner = new Border
        {
            Background = ResourceBrush("WpWarnBgBrush"),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 8),
            IsVisible = false,
            Child = warningGrid,
        };

        var form = Form();
        AddRow(form, "Remote", remoteRow, "Remote repository to push to (git push <remote> <branch>).");
        AddRow(form, "Branch", branchRow, "Local branch and its name on the remote (git push <remote> <local>:<remote>).");
        AddRow(form, string.Empty, trackCheck);
        AddRow(form, string.Empty, allTagsCheck);
        AddRow(form, string.Empty, forceCheck);

        SetBody(new StackPanel
        {
            Spacing = 12,
            Children = { form, forceBanner },
        });

        SetFooterText(ahead is > 0 ? $"\u2191 {ahead} to push" : null);
        AddCancelButton("Cancel", () => Close(null));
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
            SetClass(pushButton, "primary", !force);
            SetClass(pushButton, "danger", force);
        }

        forceCheck.IsCheckedChanged += (_, _) => UpdateForceState();
        UpdateForceState();
    }

    private CheckBox CreateCheckBox(
        string label,
        string? hint,
        bool isChecked,
        string tooltip,
        IBrush? labelBrush = null)
    {
        var content = new StackPanel { Spacing = 2 };
        var labelText = new TextBlock
        {
            Text = label,
            TextWrapping = TextWrapping.Wrap,
        };
        if (labelBrush is not null)
        {
            labelText.Foreground = labelBrush;
        }

        content.Children.Add(labelText);
        if (!string.IsNullOrWhiteSpace(hint))
        {
            content.Children.Add(new TextBlock
            {
                Text = hint,
                FontSize = ResourceDouble("UiFont11", 11),
                Foreground = ResourceBrush("WpMutedBrush"),
                TextWrapping = TextWrapping.Wrap,
            });
        }

        var checkBox = new CheckBox
        {
            Content = content,
            IsChecked = isChecked,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalContentAlignment = VerticalAlignment.Top,
        };
        ToolTip.SetTip(checkBox, tooltip);
        return checkBox;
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
