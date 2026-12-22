using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Woodpile.App.Themes;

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
        IReadOnlyList<string>? items = null,
        ConfirmOption? option = null,
        string? blockedReason = null,
        Func<Task<string?>>? readBlockedReason = null)
        : base(title, DialogSizing.WidthOnly(420))
    {
        var mark = new TextBlock
        {
            Text = "!",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Classes = { "strong" },
        };
        mark.Classes.Set("danger", dangerous);
        var icon = new Border { Child = mark, Classes = { "dialogIcon" } };
        icon.Classes.Set("danger", dangerous);

        var textStack = new StackPanel { Spacing = UiTokens.Space(4) };
        textStack.Children.Add(new TextBlock
        {
            Text = question,
            TextWrapping = TextWrapping.Wrap,
            Classes = { "heading" },
        });
        if (!string.IsNullOrWhiteSpace(detail))
        {
            textStack.Children.Add(new TextBlock
            {
                Text = detail,
                TextWrapping = TextWrapping.Wrap,
                Classes = { "body", "muted" },
            });
        }

        var header = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = UiTokens.Space(16),
        };
        header.Children.Add(icon);
        Grid.SetColumn(textStack, 1);
        header.Children.Add(textStack);

        var body = new StackPanel { Spacing = UiTokens.Space(12) };
        body.Children.Add(header);
        if (items is { Count: > 0 })
        {
            var lines = new StackPanel { Spacing = UiTokens.Space(2) };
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

        if (option is not null)
        {
            body.Children.Add(CreateOption(option));
        }

        SetBody(body);

        Button? confirmButton = null;
        void Block(string? reason)
        {
            confirmButton!.IsEnabled = reason is null;
            ToolTip.SetTip(confirmButton, reason);
        }

        async void Confirm()
        {
            // The state can change while the dialog is open.
            if (readBlockedReason is not null && await readBlockedReason() is { } reason)
            {
                Block(reason);
                return;
            }

            Close(true);
        }

        // A disabled button cannot take the focus, so Cancel gets it.
        AddCancelButton("Cancel", () => Close(false), isDefault: dangerous || blockedReason is not null);
        confirmButton = dangerous ? AddDangerButton(confirmText, Confirm) : AddPrimaryButton(confirmText, Confirm);
        ToolTip.SetShowOnDisabled(confirmButton, true);
        Block(blockedReason);
    }

    public bool HasOption { get; private set; }

    public bool IsOptionChecked { get; private set; }

    private StackPanel CreateOption(ConfirmOption option)
    {
        var check = Option(option.Label, null, true, option.Tooltip);
        var warningIcon = new Border
        {
            Child = new TextBlock
            {
                Text = "!",
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
            Classes = { "warnDot" },
        };
        var warningText = new TextBlock
        {
            Text = option.OffWarning,
            TextWrapping = TextWrapping.Wrap,
            Classes = { "text" },
        };
        var warningGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = UiTokens.Space(12),
            Children = { warningIcon, warningText },
        };
        Grid.SetColumn(warningText, 1);
        var warning = new Border
        {
            IsVisible = false,
            Child = warningGrid,
            Classes = { "banner" },
        };

        HasOption = true;
        IsOptionChecked = true;
        check.IsCheckedChanged += (_, _) =>
        {
            IsOptionChecked = check.IsChecked == true;
            warning.IsVisible = !IsOptionChecked;
        };
        return new StackPanel
        {
            Spacing = UiTokens.Space(12),
            Children = { Options(check), warning },
        };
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
}
