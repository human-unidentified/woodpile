using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Woodpile.App.Themes;

namespace Woodpile.App.Views;

public sealed class ConfirmDialog : DialogBase
{
    public ConfirmDialog(
        string title,
        string question,
        string? detail,
        string confirmText,
        bool dangerous,
        IReadOnlyList<string>? items = null,
        ConfirmOption? option = null,
        string? blockedReason = null,
        Func<bool, Task<string?>>? readBlockedReason = null,
        string? notice = null)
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
        if (notice is not null)
        {
            var warning = CreateWarning(new TextBlock { Text = notice, TextWrapping = TextWrapping.Wrap, Classes = { "text" } });
            warning.IsVisible = true;
            body.Children.Add(warning);
        }

        body.Children.Add(header);
        if (items is { Count: > 0 })
        {
            body.Children.Add(ItemsBox(items));
        }

        CheckBox? optionCheck = null;
        if (option is not null)
        {
            body.Children.Add(CreateOption(option, out optionCheck));
        }

        var blockedText = new TextBlock { TextWrapping = TextWrapping.Wrap, Classes = { "text" } };
        var blockedBanner = CreateWarning(blockedText);
        body.Children.Add(blockedBanner);

        SetBody(body);

        Button? confirmButton = null;
        void Block(string? reason)
        {
            confirmButton!.IsEnabled = reason is null;
            ToolTip.SetTip(confirmButton, reason);
            blockedText.Text = reason;
            blockedBanner.IsVisible = reason is not null;
        }

        var generation = 0;
        async Task<string?> RefreshAsync()
        {
            var current = ++generation;
            var reason = await readBlockedReason!(optionCheck?.IsChecked ?? true);
            // A newer read wins.
            if (current == generation)
            {
                Block(reason);
            }

            return reason;
        }

        var confirming = false;
        async void Confirm()
        {
            await UiErrorBoundary.RunUiAsync(this, async () =>
            {
                if (readBlockedReason is null)
                {
                    Close(true);
                    return;
                }

                // The state can change while the dialog is open. The choice must not change during this read.
                confirming = true;
                confirmButton!.IsEnabled = false;
                if (optionCheck is not null)
                {
                    optionCheck.IsEnabled = false;
                }

                string? reason;
                try
                {
                    reason = await RefreshAsync();
                }
                catch
                {
                    // The dialog stays open after an error, so the button and the option must work again.
                    confirming = false;
                    confirmButton!.IsEnabled = true;
                    if (optionCheck is not null)
                    {
                        optionCheck.IsEnabled = true;
                    }

                    throw;
                }

                if (reason is null)
                {
                    Close(true);
                    return;
                }

                confirming = false;
                if (optionCheck is not null)
                {
                    optionCheck.IsEnabled = true;
                }
            }, title);
        }

        // A disabled button cannot take the focus, so Cancel gets it.
        AddCancelButton("Cancel", () => Close(false), isDefault: dangerous || blockedReason is not null);
        confirmButton = dangerous ? AddDangerButton(confirmText, Confirm) : AddPrimaryButton(confirmText, Confirm);
        ToolTip.SetShowOnDisabled(confirmButton, true);
        Block(blockedReason);

        if (readBlockedReason is not null)
        {
            // The user can end an operation or move a file in another program and come back.
            // A read after the click would replace its result and turn the button on again.
            Activated += async (_, _) =>
            {
                if (!confirming)
                {
                    await RefreshAsync();
                }
            };
            if (optionCheck is not null)
            {
                optionCheck.IsCheckedChanged += async (_, _) => await RefreshAsync();
            }
        }
    }

    public bool HasOption { get; private set; }

    public bool IsOptionChecked { get; private set; }

    private static Border CreateWarning(TextBlock text)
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

    private StackPanel CreateOption(ConfirmOption option, out CheckBox checkBox)
    {
        var check = Option(option.Label, null, true, option.Tooltip);
        var warning = CreateWarning(new TextBlock
        {
            Text = option.OffWarning,
            TextWrapping = TextWrapping.Wrap,
            Classes = { "text" },
        });
        checkBox = check;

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
}
