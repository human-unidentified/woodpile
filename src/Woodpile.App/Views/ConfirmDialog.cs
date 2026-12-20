using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Woodpile.App.Views;

public sealed class ConfirmDialog : DialogBase
{
    private const int MaxItems = 5;

    public ConfirmDialog(
        string title,
        string question,
        string? detail,
        string confirmText,
        bool dangerous,
        IReadOnlyList<string>? items = null)
        : base(title, DialogSize.Small)
    {
        var icon = new Border
        {
            Width = 28,
            Height = 28,
            CornerRadius = new CornerRadius(14),
            Background = ResourceBrush(dangerous ? "WpDelBgBrush" : "WpSelBrush"),
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock
            {
                Text = "!",
                FontWeight = FontWeight.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = ResourceBrush(dangerous ? "WpDangerBrush" : "WpTextBrush"),
            },
        };

        var textStack = new StackPanel { Spacing = 4 };
        textStack.Children.Add(new TextBlock
        {
            Text = question,
            FontSize = ResourceDouble("UiFont13", 13),
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });
        if (!string.IsNullOrWhiteSpace(detail))
        {
            textStack.Children.Add(new TextBlock
            {
                Text = detail,
                Foreground = ResourceBrush("WpMutedBrush"),
                TextWrapping = TextWrapping.Wrap,
            });
        }

        var header = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 12,
        };
        header.Children.Add(icon);
        Grid.SetColumn(textStack, 1);
        header.Children.Add(textStack);

        var body = new StackPanel { Spacing = 12 };
        body.Children.Add(header);
        if (items is { Count: > 0 })
        {
            var lines = new StackPanel { Spacing = 2 };
            foreach (var item in items.Take(MaxItems))
            {
                lines.Children.Add(CreateItemText(item));
            }

            if (items.Count > MaxItems)
            {
                lines.Children.Add(CreateItemText($"and {items.Count - MaxItems} more"));
            }

            body.Children.Add(Box(lines));
        }

        SetBody(body);

        if (dangerous)
        {
            AddCancelButton("Cancel", () => Close(false), isDefault: true);
            AddDangerButton(confirmText, () => Close(true));
        }
        else
        {
            AddCancelButton("Cancel", () => Close(false));
            AddPrimaryButton(confirmText, () => Close(true));
        }
    }

    private static TextBlock CreateItemText(string text) => new()
    {
        Text = text,
        FontFamily = Mono,
        FontSize = ResourceDouble("UiFont11", 11),
        Foreground = ResourceBrush("WpTextBrush"),
        TextTrimming = TextTrimming.CharacterEllipsis,
    };
}
