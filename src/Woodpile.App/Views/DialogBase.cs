using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.LogicalTree;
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
    protected static FontFamily Mono { get; } = new("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono");

    private readonly ContentControl _bodyHost;
    private readonly StackPanel _buttonRow;
    private readonly ContentControl _footerLeftHost;
    private readonly TextBlock _footerText;
    private readonly TextBlock _contextBlock;
    private Control? _initialFocus;
    private bool _selectAllOnFocus;

    protected DialogBase(string title, DialogSize size, string? context = null)
    {
        Title = title;
        Width = (double)size;
        if (size == DialogSize.Large)
        {
            CanResize = true;
            MinWidth = 640;
            MinHeight = 440;
        }
        else
        {
            SizeToContent = SizeToContent.Height;
            CanResize = false;
        }

        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        CanMinimize = false;
        CanMaximize = false;
        Background = ResourceBrush("WpCardBrush");
        ActualThemeVariantChanged += (_, _) => Background = ResourceBrush("WpCardBrush");
        ApplyFontFromResources();

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto"),
        };

        var bodyRoot = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            Margin = new Thickness(24),
        };
        _contextBlock = new TextBlock
        {
            FontSize = ResourceDouble("UiFont12", 12),
            Foreground = ResourceBrush("WpMutedBrush"),
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false,
        };
        bodyRoot.Children.Add(_contextBlock);

        _bodyHost = new ContentControl
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
        };
        Grid.SetRow(_bodyHost, 1);
        bodyRoot.Children.Add(_bodyHost);
        root.Children.Add(bodyRoot);

        _footerText = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = ResourceDouble("UiFont12", 12),
            Foreground = ResourceBrush("WpMutedBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            IsVisible = false,
        };
        _footerLeftHost = new ContentControl
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0),
            Content = _footerText,
        };
        _buttonRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 8,
        };
        var footerGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
        };
        footerGrid.Children.Add(_footerLeftHost);
        Grid.SetColumn(_buttonRow, 1);
        footerGrid.Children.Add(_buttonRow);
        var footer = new Border
        {
            Background = ResourceBrush("WpPaneBrush"),
            BorderBrush = ResourceBrush("WpBorderBrush"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(24, 16),
            Child = footerGrid,
        };
        Grid.SetRow(footer, 1);
        root.Children.Add(footer);

        Content = root;
        if (!string.IsNullOrWhiteSpace(context))
        {
            SetContextText(context!);
        }

        if (Application.Current is App app)
        {
            app.FontSettingsChanged += OnFontSettingsChanged;
            Closed += (_, _) => app.FontSettingsChanged -= OnFontSettingsChanged;
        }
    }

    private void OnFontSettingsChanged()
    {
        ApplyFontFromResources();
        _contextBlock.FontSize = ResourceDouble("UiFont12", 12);
        _footerText.FontSize = ResourceDouble("UiFont12", 12);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (_initialFocus is { } target)
        {
            target.Focus();
            if (_selectAllOnFocus && target is TextBox targetBox)
            {
                targetBox.SelectAll();
            }

            return;
        }

        var box = _bodyHost.GetLogicalDescendants()
            .OfType<TextBox>()
            .FirstOrDefault(candidate => candidate.IsVisible
                && candidate.IsEnabled
                && !candidate.IsReadOnly
                && string.IsNullOrEmpty(candidate.Text));
        if (box is not null)
        {
            box.Focus();
            return;
        }

        _buttonRow.Children
            .OfType<Button>()
            .FirstOrDefault(button => button.IsDefault)
            ?.Focus();
    }

    protected void SetInitialFocus(Control control, bool selectAll = false)
    {
        _initialFocus = control;
        _selectAllOnFocus = selectAll;
    }

    protected void SetBody(Control body) => _bodyHost.Content = body;

    protected void SetContext(string prefix, string objectName, string? suffix = null, bool mono = false)
    {
        _contextBlock.Inlines = BuildNameInlines(prefix, objectName, suffix, mono);
        _contextBlock.IsVisible = true;
        _bodyHost.Margin = new Thickness(0, 24, 0, 0);
    }

    protected TextBlock Caption(string prefix, string objectName, string? suffix = null, bool mono = false)
    {
        var caption = Hint(string.Empty);
        caption.TextWrapping = TextWrapping.NoWrap;
        caption.TextTrimming = TextTrimming.CharacterEllipsis;
        caption.Inlines = BuildNameInlines(prefix, objectName, suffix, mono);
        return caption;
    }

    private static InlineCollection BuildNameInlines(string prefix, string objectName, string? suffix, bool mono)
    {
        var inlines = new InlineCollection();
        var trimmedPrefix = prefix.TrimEnd();
        if (trimmedPrefix.Length > 0)
        {
            inlines.Add(new Run($"{trimmedPrefix} ")
            {
                Foreground = ResourceBrush("WpMutedBrush"),
            });
        }

        var name = new Run(objectName)
        {
            Foreground = ResourceBrush("WpTextBrush"),
            FontWeight = FontWeight.SemiBold,
        };
        if (mono)
        {
            name.FontFamily = Mono;
        }

        inlines.Add(name);
        if (!string.IsNullOrEmpty(suffix))
        {
            inlines.Add(new Run(suffix)
            {
                Foreground = ResourceBrush("WpMutedBrush"),
            });
        }

        return inlines;
    }

    private void SetContextText(string text)
    {
        _contextBlock.Inlines = new InlineCollection
        {
            new Run(text)
            {
                Foreground = ResourceBrush("WpMutedBrush"),
            },
        };
        _contextBlock.IsVisible = true;
        _bodyHost.Margin = new Thickness(0, 24, 0, 0);
    }

    protected StackPanel Form() => new() { Spacing = 16 };

    protected void AddRow(StackPanel form, string label, Control control, string? hint = null) =>
        form.Children.Add(Labeled(label, control, hint));

    protected StackPanel Labeled(string label, Control control, string? hint = null)
    {
        var row = new StackPanel { Spacing = 8 };
        if (label.Length > 0)
        {
            row.Children.Add(new TextBlock
            {
                Text = label,
                Foreground = ResourceBrush("WpTextBrush"),
            });
        }

        row.Children.Add(control);
        if (hint is not null)
        {
            ToolTip.SetTip(row, hint);
        }

        return row;
    }

    protected TextBlock Hint(string text) => new()
    {
        Text = text,
        FontSize = ResourceDouble("UiFont12", 12),
        Foreground = ResourceBrush("WpMutedBrush"),
        TextWrapping = TextWrapping.Wrap,
    };

    protected CheckBox Option(string label, string? hint, bool isChecked, string tooltip, string? code = null)
    {
        var content = new StackPanel { Spacing = 2 };
        var labelBlock = new TextBlock
        {
            Text = label,
            TextWrapping = TextWrapping.Wrap,
        };
        if (code is not null)
        {
            labelBlock.Inlines = new InlineCollection
            {
                new Run($"{label} "),
                new Run(code)
                {
                    FontFamily = Mono,
                    FontSize = ResourceDouble("UiFont12", 12),
                },
            };
        }

        content.Children.Add(labelBlock);
        if (!string.IsNullOrWhiteSpace(hint))
        {
            content.Children.Add(Hint(hint));
        }

        return WithHint(new CheckBox
        {
            Content = content,
            IsChecked = isChecked,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalContentAlignment = VerticalAlignment.Top,
            Classes = { "opt" },
        }, tooltip);
    }

    protected StackPanel Options(params Control[] items)
    {
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.AddRange(items);
        return panel;
    }

    protected void SetFooterText(string? text, bool isError = false)
    {
        _footerText.Text = text ?? string.Empty;
        _footerText.IsVisible = !string.IsNullOrEmpty(text);
        _footerText.Foreground = ResourceBrush(isError ? "WpDangerBrush" : "WpMutedBrush");
        _footerLeftHost.Content = _footerText;
    }

    protected Border Box(Control child) => new()
    {
        BorderBrush = ResourceBrush("WpBorderBrush"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(6),
        Padding = new Thickness(10, 12),
        Child = child,
    };

    protected Control Segmented(
        IReadOnlyList<string> items,
        string selected,
        Action<string> onChanged,
        IReadOnlyDictionary<string, string>? hints = null)
    {
        var current = items.Contains(selected, StringComparer.Ordinal) ? selected : items.FirstOrDefault() ?? string.Empty;
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
        };
        var buttons = new List<(string Item, ToggleButton Button)>();
        foreach (var item in items)
        {
            var itemName = item;
            var button = new ToggleButton
            {
                Content = itemName,
                IsChecked = string.Equals(itemName, current, StringComparison.Ordinal),
            };
            if (hints is not null && hints.TryGetValue(itemName, out var hint))
            {
                ToolTip.SetTip(button, hint);
            }

            button.Classes.Add("seg");
            button.Click += (_, _) =>
            {
                if (string.Equals(current, itemName, StringComparison.Ordinal))
                {
                    button.IsChecked = true;
                    return;
                }

                current = itemName;
                foreach (var pair in buttons)
                {
                    pair.Button.IsChecked = string.Equals(pair.Item, current, StringComparison.Ordinal);
                }

                onChanged(current);
            };
            buttons.Add((itemName, button));
            panel.Children.Add(button);
        }

        var border = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = panel,
        };
        border.Classes.Add("seg");
        return border;
    }

    protected Button AddButton(
        string text,
        Action onClick,
        DialogButtonKind kind = DialogButtonKind.Outline,
        bool isDefault = false,
        bool isCancel = false)
    {
        var button = CreateButton(text, onClick, kind, isDefault, isCancel);
        _buttonRow.Children.Add(button);
        return button;
    }

    protected Button AddFooterLeftButton(
        string text,
        Action onClick,
        DialogButtonKind kind = DialogButtonKind.Outline)
    {
        var button = CreateButton(text, onClick, kind);
        _footerLeftHost.Content = button;
        return button;
    }

    private static Button CreateButton(
        string text,
        Action onClick,
        DialogButtonKind kind,
        bool isDefault = false,
        bool isCancel = false)
    {
        var button = new Button
        {
            Content = text,
            IsDefault = isDefault,
            IsCancel = isCancel,
        };
        button.Classes.Add("dlg");
        button.Classes.Add(kind switch
        {
            DialogButtonKind.Primary => "primary",
            DialogButtonKind.Danger => "danger",
            _ => "outline",
        });
        button.Click += (_, _) => onClick();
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

    protected static T WithHint<T>(T control, string hint) where T : Control
    {
        ToolTip.SetTip(control, hint);
        return control;
    }

    protected static T WithWidth<T>(T control, double width) where T : Control
    {
        control.Width = width;
        return control;
    }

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

    protected static Thickness ScrollGutter =>
        Application.Current is { } app
        && app.TryFindResource("WpScrollBarGutter", app.ActualThemeVariant, out var value)
        && value is Thickness gutter
            ? gutter
            : new Thickness(0, 0, 12, 0);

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
