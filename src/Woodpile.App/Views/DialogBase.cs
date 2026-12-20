using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Woodpile.App.Views;

public enum DialogButtonKind
{
    Outline,
    Primary,
    Danger,
}

public abstract class DialogBase : Window
{
    private readonly ContentControl _bodyHost;
    private readonly StackPanel _buttonRow;
    private readonly TextBlock _titleBlock;

    protected DialogBase(string title, string? subtitle = null)
    {
        Title = title;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = ResourceBrush("WpCardBrush");
        ActualThemeVariantChanged += (_, _) => Background = ResourceBrush("WpCardBrush");
        ApplyFontFromResources();

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"),
            Margin = new Thickness(20),
        };
        _titleBlock = new TextBlock
        {
            Text = title,
            FontSize = ResourceDouble("UiFont16", 16),
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        };
        root.Children.Add(_titleBlock);

        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            var subtitleBlock = new TextBlock
            {
                Text = subtitle,
                Foreground = ResourceBrush("WpMutedBrush"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0),
            };
            Grid.SetRow(subtitleBlock, 1);
            root.Children.Add(subtitleBlock);
        }

        _bodyHost = new ContentControl
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Margin = new Thickness(0, 12, 0, 0),
        };
        Grid.SetRow(_bodyHost, 2);
        root.Children.Add(_bodyHost);

        _buttonRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 12, 0, 0),
        };
        Grid.SetRow(_buttonRow, 3);
        root.Children.Add(_buttonRow);
        Content = root;
        if (Application.Current is App app)
        {
            app.FontSettingsChanged += OnFontSettingsChanged;
            Closed += (_, _) => app.FontSettingsChanged -= OnFontSettingsChanged;
        }
    }

    private void OnFontSettingsChanged()
    {
        ApplyFontFromResources();
        _titleBlock.FontSize = ResourceDouble("UiFont16", 16);
    }

    protected void SetBody(Control body) => _bodyHost.Content = body;

    protected Button AddButton(
        string text,
        Action onClick,
        DialogButtonKind kind = DialogButtonKind.Outline,
        bool isDefault = false,
        bool isCancel = false)
    {
        var button = new Button
        {
            Content = text,
            IsDefault = isDefault,
            IsCancel = isCancel,
            MinWidth = 76,
        };
        button.Classes.Add(kind switch
        {
            DialogButtonKind.Primary => "primary",
            DialogButtonKind.Danger => "danger",
            _ => "outline",
        });
        button.Click += (_, _) => onClick();
        _buttonRow.Children.Add(button);
        return button;
    }

    protected Button AddCancelButton(string text = "Cancel", Action? onClick = null, bool isDefault = false) =>
        AddButton(text, onClick ?? (() => Close()), DialogButtonKind.Outline, isDefault, isCancel: true);

    protected Button AddPrimaryButton(
        string text,
        Action onClick,
        bool isDefault = true,
        bool isCancel = false) =>
        AddButton(text, onClick, DialogButtonKind.Primary, isDefault, isCancel);

    protected Button AddDangerButton(string text, Action onClick, bool isDefault = false) =>
        AddButton(text, onClick, DialogButtonKind.Danger, isDefault);

    protected static IBrush ResourceBrush(string key)
    {
        if (Application.Current is { } app
            && app.TryFindResource(key, app.ActualThemeVariant, out var value)
            && value is IBrush brush)
        {
            return brush;
        }

        return Brushes.Transparent;
    }

    protected static double ResourceDouble(string key, double fallback) =>
        Application.Current is { } app
        && app.TryFindResource(key, app.ActualThemeVariant, out var value)
        && value is double number
            ? number
            : fallback;

    private void ApplyFontFromResources()
    {
        if (Application.Current is not { } app)
        {
            return;
        }

        if (app.TryFindResource("UiFontFamily", app.ActualThemeVariant, out var familyValue)
            && familyValue is FontFamily family)
        {
            FontFamily = family;
        }

        if (app.TryFindResource("UiFontWeight", app.ActualThemeVariant, out var weightValue)
            && weightValue is FontWeight weight)
        {
            FontWeight = weight;
        }

        FontStyle = FontStyle.Normal;
        FontStretch = FontStretch.Normal;
        FontSize = ResourceDouble("UiFont14", 14);
    }
}
