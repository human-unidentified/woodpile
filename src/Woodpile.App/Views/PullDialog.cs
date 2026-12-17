using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed class PullDialog : Window
{
    public PullDialog(
        IReadOnlyList<RemoteItem> remotes,
        IReadOnlyList<string> remoteBranches,
        string localBranch,
        string selectedRemote,
        string selectedRemoteBranch,
        bool commitMerged,
        bool includeMessages,
        bool noFastForward,
        bool rebase,
        Func<string, Task<IReadOnlyList<string>>> loadRemoteBranches)
    {
        Title = "Pull";
        Width = 760;
        SizeToContent = SizeToContent.Height;
        MinWidth = 620;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var remoteNames = remotes.Select(remote => remote.Name).ToList();
        var remoteCombo = new ComboBox { ItemsSource = remoteNames, HorizontalAlignment = HorizontalAlignment.Stretch };
        var urlBox = new TextBox { IsReadOnly = true, HorizontalAlignment = HorizontalAlignment.Stretch };
        var branches = remoteBranches.ToList();
        var branchCombo = new ComboBox { ItemsSource = branches, HorizontalAlignment = HorizontalAlignment.Stretch };
        var refreshButton = new Button { Content = "Refresh" };

        void UpdateUrl()
        {
            var selected = remoteCombo.SelectedItem as string;
            urlBox.Text = remotes.FirstOrDefault(remote => remote.Name == selected)?.Url ?? string.Empty;
        }

        remoteCombo.SelectedItem = remoteNames.Contains(selectedRemote, StringComparer.Ordinal)
            ? selectedRemote
            : remoteNames.FirstOrDefault();
        remoteCombo.SelectionChanged += (_, _) =>
        {
            UpdateUrl();
            var local = remoteBranches.ToList();
            branchCombo.ItemsSource = local;
            if (!local.Contains(selectedRemoteBranch, StringComparer.Ordinal) && local.Count > 0)
            {
                branchCombo.SelectedItem = local[0];
            }
        };
        UpdateUrl();
        branchCombo.SelectedItem = branches.Contains(selectedRemoteBranch, StringComparer.Ordinal)
            ? selectedRemoteBranch
            : branches.FirstOrDefault();
        refreshButton.Click += async (_, _) =>
        {
            var remote = remoteCombo.SelectedItem as string;
            if (string.IsNullOrEmpty(remote))
            {
                return;
            }

            refreshButton.IsEnabled = false;
            try
            {
                var loaded = await loadRemoteBranches(remote);
                branches = loaded.ToList();
                branchCombo.ItemsSource = branches;
                if (!branches.Contains(selectedRemoteBranch, StringComparer.Ordinal) && branches.Count > 0)
                {
                    branchCombo.SelectedItem = branches[0];
                }
            }
            finally
            {
                refreshButton.IsEnabled = true;
            }
        };

        var commitBox = new CheckBox { Content = "Commit merged changes immediately", IsChecked = commitMerged };
        var messagesBox = new CheckBox { Content = "Include messages from commits being merged in merge commit", IsChecked = includeMessages };
        var noFfBox = new CheckBox { Content = "Create a new commit even if fast-forward is possible", IsChecked = noFastForward };
        var rebaseBox = new CheckBox { Content = "Rebase instead of merge (WARNING: make sure you haven't pushed your changes)", IsChecked = rebase };
        rebaseBox.IsCheckedChanged += (_, _) =>
        {
            var merging = rebaseBox.IsChecked != true;
            commitBox.IsEnabled = merging;
            messagesBox.IsEnabled = merging;
            noFfBox.IsEnabled = merging;
        };
        var merging = rebaseBox.IsChecked != true;
        commitBox.IsEnabled = merging;
        messagesBox.IsEnabled = merging;
        noFfBox.IsEnabled = merging;

        var pullButton = new Button { Content = "Pull", IsDefault = true };
        var cancelButton = new Button { Content = "Cancel", IsCancel = true };
        pullButton.Click += (_, _) =>
        {
            var remote = remoteCombo.SelectedItem as string ?? string.Empty;
            var branch = branchCombo.SelectedItem as string ?? string.Empty;
            if (string.IsNullOrEmpty(remote) || string.IsNullOrEmpty(branch))
            {
                return;
            }

            Close(new PullDialogResult(
                remote,
                branch,
                commitBox.IsChecked == true,
                messagesBox.IsChecked == true,
                noFfBox.IsChecked == true,
                rebaseBox.IsChecked == true));
        };
        cancelButton.Click += (_, _) => Close(null);

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("150,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto"), RowSpacing = 8, ColumnSpacing = 8 };
        AddRow(grid, 0, "Pull from remote:", remoteCombo);
        AddRow(grid, 1, string.Empty, urlBox);
        var branchRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        branchRow.Children.Add(branchCombo);
        Grid.SetColumn(refreshButton, 1);
        refreshButton.Margin = new Thickness(8, 0, 0, 0);
        branchRow.Children.Add(refreshButton);
        AddRow(grid, 2, "Remote branch to pull:", branchRow);
        AddRow(grid, 3, "Pull into local branch:", new TextBlock { Text = localBranch, VerticalAlignment = VerticalAlignment.Center });

        var optionsPanel = new StackPanel { Margin = new Thickness(8), Spacing = 6, Children = { commitBox, messagesBox, noFfBox, rebaseBox } };
        var optionsBox = new Border { BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Child = optionsPanel };
        Grid.SetColumn(optionsBox, 0);
        Grid.SetColumnSpan(optionsBox, 2);
        Grid.SetRow(optionsBox, 4);
        grid.Children.Add(optionsBox);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 10, 0, 0),
            Children = { pullButton, cancelButton },
        };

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
                        Text = "Pull",
                        Foreground = Brushes.White,
                        FontWeight = FontWeight.SemiBold,
                        HorizontalAlignment = HorizontalAlignment.Center,
                    },
                },
                grid,
                buttons,
            },
        };
    }

    private static void AddRow(Grid grid, int row, string label, Control control)
    {
        if (label.Length > 0)
        {
            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(text, row);
            Grid.SetColumn(text, 0);
            grid.Children.Add(text);
        }

        Grid.SetRow(control, row);
        Grid.SetColumn(control, 1);
        grid.Children.Add(control);
    }
}
