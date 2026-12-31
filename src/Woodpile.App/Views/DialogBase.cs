using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Threading;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public enum DialogButtonKind
{
    Outline,
    Primary,
    Danger,
}

public abstract class DialogBase : Window
{
    protected static FontFamily Mono => UiTokens.MonoFontFamily;

    private readonly ContentControl _bodyHost;
    private readonly StackPanel _buttonRow;
    private readonly ContentControl _footerLeftHost;
    private readonly TextBlock _footerText;
    private readonly TextBlock _contextBlock;
    private Control? _initialFocus;
    private bool _selectAllOnFocus;
    private bool _fitHeightOnOpen;
    private readonly bool _remembersSize;
    private Size? _savedSize;
    private bool _openMaximized;
    private Size _openSize;
    private Size _normalSize;

    protected DialogBase(string title, DialogSizing sizing, string? context = null)
    {
        Title = title;
        Classes.Add("dialog");
        ApplySizing(sizing);
        _remembersSize = sizing.Resize == DialogResize.Both && sizing.RemembersSize;

        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        CanMinimize = false;
        CanMaximize = false;
        this[!BackgroundProperty] = new DynamicResourceExtension("WpCardBrush");
        WindowFonts.Attach(this);
        this.Bind(FontSizeProperty, this.GetResourceObservable("UiFont14"));

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto"),
        };

        var bodyRoot = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            Margin = UiTokens.Thickness("WpDialogPadding"),
        };
        _contextBlock = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false,
            Classes = { "caption", "muted" },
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
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
            IsVisible = false,
            Classes = { "caption", "muted" },
        };
        _footerLeftHost = new ContentControl
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, UiTokens.Space(12), 0),
            Content = _footerText,
        };
        _buttonRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = UiTokens.Space(8),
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
            [!Border.BackgroundProperty] = new DynamicResourceExtension("WpPaneBrush"),
            Padding = UiTokens.Thickness("WpDialogFooterPadding"),
            Child = footerGrid,
            Classes = { "lineTop" },
        };
        Grid.SetRow(footer, 1);
        root.Children.Add(footer);

        Content = root;
        if (!string.IsNullOrWhiteSpace(context))
        {
            SetContextText(context!);
        }

    }

    private void ApplySizing(DialogSizing sizing)
    {
        Width = sizing.Width;
        MinWidth = sizing.MinWidth;
        if (sizing.MinHeight is { } minHeight)
        {
            MinHeight = minHeight;
        }

        CanResize = sizing.Resize != DialogResize.Fixed;
        if (sizing.Height is { } height)
        {
            Height = height;
            SizeToContent = SizeToContent.Manual;
        }
        else
        {
            SizeToContent = SizeToContent.Height;
        }

        _fitHeightOnOpen = sizing.Resize == DialogResize.Both && sizing.Height is null;

        if (sizing.Resize == DialogResize.Width)
        {
            MaxWidth = UiTokens.Size("WpDialogMaxWidth");
            Resized += (_, _) =>
            {
                if (SizeToContent != SizeToContent.Height)
                {
                    SizeToContent = SizeToContent.Height;
                }
            };
        }
    }

    // MainWindow is the one owner of the settings file, also for a dialog of another window.
    private static MainWindowViewModel? Preferences =>
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow?.DataContext
            as MainWindowViewModel;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        // Show sets IsVisible before it reads the size and centers the window. A derived constructor is done by then.
        if (_remembersSize && change.Property == IsVisibleProperty && change.GetNewValue<bool>())
        {
            ApplySavedSize();
        }
    }

    private void ApplySavedSize()
    {
        if (Preferences?.DialogSize(GetType().Name) is not { Width: { } width, Height: { } height } saved)
        {
            return;
        }

        var size = WindowPlacement.FitSize(this, new Size(width, height), new Size(MinWidth, MinHeight));
        _savedSize = size;
        Width = size.Width;
        // With no minimum height, the content height at the first layout is the minimum. It must come first.
        if (MinHeight > 0)
        {
            SizeToContent = SizeToContent.Manual;
            Height = size.Height;
        }

        _openMaximized = saved.Maximized;
        if (saved.Maximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    protected override void OnResized(WindowResizedEventArgs e)
    {
        base.OnResized(e);
        // A maximize reports the new size before the new state, so read both later.
        Dispatcher.UIThread.Post(() =>
        {
            if (IsVisible && WindowState == WindowState.Normal)
            {
                _normalSize = ClientSize;
            }
        });
    }

    protected override void OnClosed(EventArgs e)
    {
        var maximized = WindowState == WindowState.Maximized;
        // A size that the user did not change is not saved, so a smaller screen does not replace the saved one.
        var stateChanged = maximized != _openMaximized;
        if (_remembersSize && _openSize != default && (maximized || stateChanged || _normalSize != _openSize))
        {
            Preferences?.SaveDialogSize(GetType().Name, _normalSize.Width, _normalSize.Height, maximized);
        }

        base.OnClosed(e);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (_fitHeightOnOpen)
        {
            var startHeight = ClientSize.Height;
            SizeToContent = SizeToContent.Manual;
            Height = startHeight;
            MaxHeight = double.PositiveInfinity;
            if (MinHeight <= 0)
            {
                MinHeight = startHeight;
            }
        }

        _openSize = _normalSize = new Size(ClientSize.Width, double.IsNaN(Height) ? ClientSize.Height : Height);
        if (_savedSize is { } savedSize)
        {
            _openSize = _normalSize = new Size(savedSize.Width, Math.Max(MinHeight, savedSize.Height));
            // A second change of the height during Show is lost, so it waits.
            Dispatcher.UIThread.Post(FitSavedSizeOnScreen, DispatcherPriority.Loaded);
        }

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

        var fallback = _buttonRow.Children.OfType<Button>().FirstOrDefault(button => button.IsDefault);
        // A question starts on "Cancel". Only a focus from the keyboard shows its frame.
        fallback?.Focus(fallback.IsCancel ? NavigationMethod.Tab : NavigationMethod.Unspecified);
    }

    private void FitSavedSizeOnScreen()
    {
        if (WindowState != WindowState.Normal)
        {
            return;
        }

        Height = _openSize.Height;
        // Only an open window knows the size of its frame.
        WindowPlacement.KeepOnScreen(this);
        _openSize = _normalSize = new Size(Width, Height);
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
        _bodyHost.Margin = new Thickness(0, UiTokens.Space(24), 0, 0);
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
            inlines.Add(new Run($"{trimmedPrefix} ") { Classes = { "muted" } });
        }

        var name = new Run(objectName) { Classes = { "strong" } };
        if (mono)
        {
            name.Classes.Add("mono");
        }

        inlines.Add(name);
        if (!string.IsNullOrEmpty(suffix))
        {
            inlines.Add(new Run(suffix) { Classes = { "muted" } });
        }

        return inlines;
    }

    private void SetContextText(string text)
    {
        _contextBlock.Inlines = new InlineCollection
        {
            new Run(text) { Classes = { "muted" } },
        };
        _contextBlock.IsVisible = true;
        _bodyHost.Margin = new Thickness(0, UiTokens.Space(24), 0, 0);
    }

    protected static Border CreateWarning(TextBlock text)
    {
        var icon = new Border
        {
            Child = new TextBlock
            {
                Text = "!",
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
            Classes = { "warnDot" },
        };
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = UiTokens.Space(12),
            Children = { icon, text },
        };
        Grid.SetColumn(text, 1);
        return new Border
        {
            IsVisible = false,
            Child = grid,
            Classes = { "banner" },
        };
    }

    protected StackPanel Form() => new() { Classes = { "form" } };

    protected Grid FormRows(int fillIndex, params Control[] rows)
    {
        var grid = new Grid { RowSpacing = UiTokens.Space(16) };
        for (var index = 0; index < rows.Length; index++)
        {
            grid.RowDefinitions.Add(new RowDefinition(index == fillIndex ? GridLength.Star : GridLength.Auto));
            Grid.SetRow(rows[index], index);
            grid.Children.Add(rows[index]);
        }

        return grid;
    }

    protected Grid LabeledFill(string label, Control control, string? hint = null)
    {
        var grid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            RowSpacing = UiTokens.Space(8),
        };
        grid.Children.Add(new TextBlock
        {
            Text = label,
            [!TextBlock.ForegroundProperty] = new DynamicResourceExtension("WpTextBrush"),
        });
        Grid.SetRow(control, 1);
        grid.Children.Add(control);
        if (hint is not null)
        {
            ToolTip.SetTip(grid, hint);
        }

        return grid;
    }

    protected void AddRow(StackPanel form, string label, Control control, string? hint = null) =>
        form.Children.Add(Labeled(label, control, hint));

    protected StackPanel Labeled(string label, Control control, string? hint = null)
    {
        var row = new StackPanel { Classes = { "field" } };
        if (label.Length > 0)
        {
            row.Children.Add(new TextBlock
            {
                Text = label,
                [!TextBlock.ForegroundProperty] = new DynamicResourceExtension("WpTextBrush"),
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
        TextWrapping = TextWrapping.Wrap,
        Classes = { "caption", "muted" },
    };

    protected static StackPanel Below(Control field, Control caption) => new()
    {
        Spacing = UiTokens.Space(4),
        Children = { field, caption },
    };

    protected CheckBox Option(string label, string? hint, bool isChecked, string tooltip, string? code = null)
    {
        var content = new StackPanel { Spacing = UiTokens.Space(2) };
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
                new Run(code) { Classes = { "mono", "caption" } },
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
        var panel = new StackPanel { Classes = { "options" } };
        panel.Children.AddRange(items);
        return panel;
    }

    protected void SetFooterText(string? text, bool isError = false)
    {
        _footerText.Text = text ?? string.Empty;
        _footerText.IsVisible = !string.IsNullOrEmpty(text);
        ToolTip.SetTip(_footerText, string.IsNullOrEmpty(text) ? null : text);
        _footerText.Classes.Set("danger", isError);
        _footerLeftHost.Content = _footerText;
    }

    protected Border Box(Control child) => new()
    {
        Child = child,
        Classes = { "card" },
    };

    /// <summary>The first items of a list, one in each line, and the number of the others.</summary>
    protected Border ItemsBox(IReadOnlyList<string> items) => ItemsBox(items, CreateItemText);

    protected Border ItemsBox<T>(IReadOnlyList<T> items, Func<T, Control> createItem)
    {
        const int maxItems = 5;
        var lines = new StackPanel { Spacing = UiTokens.Space(2) };
        lines.Children.AddRange(items.Take(maxItems).Select(createItem));
        if (items.Count > maxItems)
        {
            lines.Children.Add(CreateItemText($"and {items.Count - maxItems} more"));
        }

        return Box(lines);
    }

    private static TextBlock CreateItemText(string text)
    {
        var block = new TextBlock
        {
            Text = text,
            TextTrimming = TextTrimming.PrefixCharacterEllipsis,
            Classes = { "mono", "text" },
        };
        ToolTip.SetTip(block, text);
        return block;
    }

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
            Spacing = UiTokens.Space(2),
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
        if (kind == DialogButtonKind.Danger)
        {
            // Enter must never confirm a dangerous action, even when its button has focus.
            button.AddHandler(
                InputElement.KeyDownEvent,
                (_, e) =>
                {
                    if (e.Key == Key.Enter)
                    {
                        e.Handled = true;
                    }
                },
                RoutingStrategies.Tunnel);
        }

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

    protected static Thickness ScrollGutter => UiTokens.Thickness("WpScrollBarGutter");

}
