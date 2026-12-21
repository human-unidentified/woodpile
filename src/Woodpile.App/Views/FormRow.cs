using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Woodpile.App.Themes;

namespace Woodpile.App.Views;

public sealed class FormRow : Border
{
    private readonly Grid _grid;
    private readonly Control _label;
    private readonly Control _editor;
    private readonly bool _alignTop;
    private bool _narrow;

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
        _alignTop = alignTop;
        var label = new StackPanel { Spacing = UiTokens.Space(2) };
        label.Children.Add(new TextBlock
        {
            Text = title,
            TextWrapping = TextWrapping.Wrap,
            Classes = { "caption" },
        });
        if (description is not null)
        {
            label.Children.Add(description);
        }

        _label = label;
        _editor = ApplyWidth(editor, width);
        _grid = new Grid
        {
            ColumnSpacing = UiTokens.Space(16),
            RowSpacing = UiTokens.Space(8),
            MinHeight = 44,
        };
        _grid.Children.Add(_label);
        _grid.Children.Add(_editor);
        Padding = new Thickness(UiTokens.Space(12), UiTokens.Space(8));
        Child = _grid;
        if (hint is not null)
        {
            ToolTip.SetTip(this, hint);
        }

        Arrange(narrow: false);
    }

    public void SetNarrow(bool narrow)
    {
        if (narrow != _narrow)
        {
            Arrange(narrow);
        }
    }

    private void Arrange(bool narrow)
    {
        _narrow = narrow;
        var vertical = _alignTop ? VerticalAlignment.Top : VerticalAlignment.Center;
        _label.VerticalAlignment = narrow ? VerticalAlignment.Top : vertical;
        _editor.VerticalAlignment = narrow ? VerticalAlignment.Top : vertical;
        if (narrow)
        {
            _grid.ColumnDefinitions = new ColumnDefinitions("*");
            _grid.RowDefinitions = new RowDefinitions("Auto,Auto");
            Grid.SetRow(_label, 0);
            Grid.SetColumn(_label, 0);
            Grid.SetRow(_editor, 1);
            Grid.SetColumn(_editor, 0);
        }
        else
        {
            _grid.RowDefinitions = new RowDefinitions("Auto");
            _grid.ColumnDefinitions = new ColumnDefinitions
            {
                new ColumnDefinition { Width = new GridLength(UiTokens.Size("WpFormLabelWidth")) },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
            };
            Grid.SetRow(_label, 0);
            Grid.SetColumn(_label, 0);
            Grid.SetRow(_editor, 0);
            Grid.SetColumn(_editor, 1);
        }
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
