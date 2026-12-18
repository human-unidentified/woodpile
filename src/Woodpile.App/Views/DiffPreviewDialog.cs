using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Woodpile.App.Controls;
using Woodpile.Core.Model;

namespace Woodpile.App.Views;

public sealed class DiffPreviewDialog : Window
{
    public DiffPreviewDialog(string title, string header, IReadOnlyList<DiffLine> lines)
    {
        Title = title;
        Width = 1000;
        Height = 700;
        MinWidth = 640;
        MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        var headerText = new TextBlock
        {
            Text = header,
            Margin = new Thickness(12, 8),
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = new SolidColorBrush(Color.Parse("#6B7280")),
        };
        var diffView = new DiffViewControl { Lines = lines };
        var closeButton = new Button
        {
            Content = "Close",
            IsCancel = true,
            IsDefault = true,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(12, 8),
            MinWidth = 80,
        };
        closeButton.Click += (_, _) => Close();

        grid.Children.Add(headerText);
        Grid.SetRow(diffView, 1);
        grid.Children.Add(diffView);
        Grid.SetRow(closeButton, 2);
        grid.Children.Add(closeButton);
        Content = grid;
    }
}
