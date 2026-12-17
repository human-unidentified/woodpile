using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed class PushDialog : Window
{
    public PushDialog(
        string repoTitle,
        IReadOnlyList<RemoteItem> remotes,
        string localBranch,
        string remoteBranch,
        string selectedRemote,
        bool track,
        bool pushAllTags,
        bool forcePush)
    {
        Title = $"Push : {repoTitle}";
        Width = 860;
        Height = 460;
        MinWidth = 700;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var remoteNames = remotes.Select(remote => remote.Name).ToList();
        var remoteCombo = new ComboBox { ItemsSource = remoteNames, MinWidth = 180 };
        var urlBox = new TextBox { IsReadOnly = true, HorizontalAlignment = HorizontalAlignment.Stretch };
        void UpdateUrl()
        {
            var selected = remoteCombo.SelectedItem as string;
            urlBox.Text = remotes.FirstOrDefault(remote => remote.Name == selected)?.Url ?? string.Empty;
        }

        remoteCombo.SelectedItem = remoteNames.Contains(selectedRemote, StringComparer.Ordinal)
            ? selectedRemote
            : remoteNames.FirstOrDefault();
        remoteCombo.SelectionChanged += (_, _) => UpdateUrl();
        UpdateUrl();

        var pushCheck = new CheckBox { IsChecked = true };
        var localText = new TextBlock { Text = localBranch, VerticalAlignment = VerticalAlignment.Center };
        var remoteBranchBox = new TextBox { Text = remoteBranch };
        var trackCheck = new CheckBox { IsChecked = track };
        var selectAllCheck = new CheckBox { Content = "Select All", IsChecked = true };
        selectAllCheck.IsCheckedChanged += (_, _) => pushCheck.IsChecked = selectAllCheck.IsChecked == true;

        var allTagsCheck = new CheckBox { Content = "Push all tags", IsChecked = pushAllTags };
        var forceCheck = new CheckBox { Content = "Force Push", IsChecked = forcePush };
        var pushButton = new Button { Content = "Push", IsDefault = true };
        var cancelButton = new Button { Content = "Cancel", IsCancel = true };
        pushCheck.IsCheckedChanged += (_, _) => pushButton.IsEnabled = pushCheck.IsChecked == true;
        pushButton.Click += (_, _) => Close(new PushDialogResult(
            remoteCombo.SelectedItem as string ?? string.Empty,
            localBranch,
            string.IsNullOrWhiteSpace(remoteBranchBox.Text) ? localBranch : remoteBranchBox.Text!.Trim(),
            trackCheck.IsChecked == true,
            allTagsCheck.IsChecked == true,
            forceCheck.IsChecked == true));
        cancelButton.Click += (_, _) => Close(null);

        var branchesGrid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*"),
            Margin = new Thickness(8),
        };
        var headerRow = new Grid { ColumnDefinitions = new ColumnDefinitions("70,*,*,70") };
        headerRow.Children.Add(Place(new TextBlock { Text = "Push?" }, 0, 0));
        headerRow.Children.Add(Place(new TextBlock { Text = "Local branch" }, 1, 0));
        headerRow.Children.Add(Place(new TextBlock { Text = "Remote branch" }, 2, 0));
        headerRow.Children.Add(Place(new TextBlock { Text = "Track?" }, 3, 0));
        Grid.SetRow(headerRow, 0);
        branchesGrid.Children.Add(headerRow);

        var branchRow = new Grid { ColumnDefinitions = new ColumnDefinitions("70,*,*,70"), Margin = new Thickness(0, 6, 0, 0) };
        branchRow.Children.Add(Place(pushCheck, 0, 0));
        branchRow.Children.Add(Place(localText, 1, 0));
        branchRow.Children.Add(Place(remoteBranchBox, 2, 0));
        branchRow.Children.Add(Place(trackCheck, 3, 0));
        Grid.SetRow(branchRow, 1);
        branchesGrid.Children.Add(branchRow);

        var selectRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0), Children = { selectAllCheck } };
        Grid.SetRow(selectRow, 2);
        branchesGrid.Children.Add(selectRow);

        var root = new Grid { Margin = new Thickness(12), RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto") };
        var header = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#808080")),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8),
            Child = new TextBlock
            {
                Text = $"Push : {repoTitle}",
                Foreground = Brushes.White,
                FontWeight = FontWeight.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
            },
        };
        root.Children.Add(header);

        var remoteGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,200,*"), Margin = new Thickness(0, 10, 0, 10) };
        remoteGrid.Children.Add(new TextBlock { Text = "Push to repository:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        Grid.SetColumn(remoteCombo, 1);
        remoteGrid.Children.Add(remoteCombo);
        Grid.SetColumn(urlBox, 2);
        remoteGrid.Children.Add(urlBox);
        Grid.SetRow(remoteGrid, 1);
        root.Children.Add(remoteGrid);

        var branchesBox = new Border
        {
            BorderBrush = Brushes.Gray,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8),
            Child = branchesGrid,
        };
        Grid.SetRow(branchesBox, 2);
        root.Children.Add(branchesBox);

        var buttonsRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto,Auto"), Margin = new Thickness(0, 10, 0, 0) };
        buttonsRow.Children.Add(allTagsCheck);
        Grid.SetColumn(forceCheck, 1);
        forceCheck.Margin = new Thickness(12, 0, 0, 0);
        buttonsRow.Children.Add(forceCheck);
        Grid.SetColumn(pushButton, 3);
        buttonsRow.Children.Add(pushButton);
        Grid.SetColumn(cancelButton, 4);
        cancelButton.Margin = new Thickness(8, 0, 0, 0);
        buttonsRow.Children.Add(cancelButton);
        Grid.SetRow(buttonsRow, 3);
        root.Children.Add(buttonsRow);

        Content = root;
    }

    private static Control Place(Control control, int column, int row)
    {
        Grid.SetColumn(control, column);
        Grid.SetRow(control, row);
        return control;
    }

}
