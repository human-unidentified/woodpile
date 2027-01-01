using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Woodpile.App.Themes;

namespace Woodpile.App.Views;

public sealed class FormRow : Border
{
    private const int LabelMaxLines = 2;
    private readonly ColumnDefinition _labelColumn;

    public FormRow(
        string title,
        string? description,
        Control editor,
        EditorWidth width,
        string? hint = null,
        bool alignTop = false)
        : this(title, description is null ? null : CreateDescription(description), editor, width, hint, alignTop)
    {
    }

    public FormRow(
        string title,
        TextBlock? description,
        Control editor,
        EditorWidth width,
        string? hint = null,
        bool alignTop = false)
    {
        var label = new StackPanel { Spacing = UiTokens.Space(2) };
        label.Children.Add(new TextBlock
        {
            Text = title,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = LabelMaxLines,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Classes = { "caption" },
        });
        if (description is not null)
        {
            description.MaxLines = LabelMaxLines;
            description.TextTrimming = TextTrimming.CharacterEllipsis;
            label.Children.Add(description);
            var fullText = string.IsNullOrEmpty(description.Text) ? title : $"{title}. {description.Text}";
            ToolTip.SetTip(label, hint is null ? fullText : $"{fullText}\n{hint}");
        }

        var checkBox = editor as CheckBox ?? (editor as Panel)?.Children.OfType<CheckBox>().FirstOrDefault();
        if (checkBox is not null)
        {
            ToggleOnClick(label, checkBox);
        }

        var vertical = alignTop ? VerticalAlignment.Top : VerticalAlignment.Center;
        label.VerticalAlignment = vertical;
        var control = ApplyWidth(editor, width);
        control.VerticalAlignment = vertical;
        _labelColumn = new ColumnDefinition { Width = new GridLength(UiTokens.Size("WpFormLabelWidth")) };
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions
            {
                _labelColumn,
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
            },
            ColumnSpacing = UiTokens.Space(16),
            MinHeight = 44,
        };
        Grid.SetColumn(control, 1);
        grid.Children.Add(label);
        grid.Children.Add(control);
        Padding = new Thickness(UiTokens.Space(12), UiTokens.Space(8));
        Child = grid;
        if (hint is not null)
        {
            ToolTip.SetTip(this, hint);
        }
    }

    public void SetCompact(bool compact) =>
        _labelColumn.Width = new GridLength(UiTokens.Size(compact ? "WpFormLabelCompactWidth" : "WpFormLabelWidth"));

    // The label has its own column, so it cannot be the Content of the check box.
    private static void ToggleOnClick(Panel label, CheckBox checkBox)
    {
        // Without a background the space between two words takes no click.
        label.Background = Brushes.Transparent;
        // Not Tapped: it skips the second of two fast clicks, and a check box counts both.
        label.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left
                && new Rect(label.Bounds.Size).Contains(e.GetPosition(label))
                && checkBox.IsEffectivelyEnabled)
            {
                checkBox.Focus(NavigationMethod.Pointer);
                checkBox.IsChecked = checkBox.IsChecked != true;
                e.Handled = true;
            }
        };
    }

    private static Control ApplyWidth(Control editor, EditorWidth width)
    {
        switch (width)
        {
            case EditorWidth.Fill:
                editor.HorizontalAlignment = HorizontalAlignment.Stretch;
                return editor;
            case EditorWidth.Medium:
                // A star column with MaxWidth keeps the field at the left edge. A stretched control with MaxWidth is centered.
                editor.HorizontalAlignment = HorizontalAlignment.Stretch;
                var limit = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions
                    {
                        new ColumnDefinition
                        {
                            Width = new GridLength(1, GridUnitType.Star),
                            MaxWidth = UiTokens.Size("WpFormFieldMaxWidth"),
                        },
                    },
                };
                limit.Children.Add(editor);
                return limit;
            default:
                editor.HorizontalAlignment = HorizontalAlignment.Left;
                return editor;
        }
    }

    private static TextBlock CreateDescription(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Classes = { "caption", "muted" },
    };
}
