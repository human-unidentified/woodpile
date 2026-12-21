using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Woodpile.App.Themes;

namespace Woodpile.App.Views;

public sealed class FormPage : Grid
{
    private const double BreakpointMargin = 16;
    private readonly StackPanel _stack;
    private bool _narrow;

    public FormPage(params Control[] cards)
    {
        // A star column with MaxWidth limits the page and keeps it at the left edge.
        ColumnDefinitions = new ColumnDefinitions
        {
            new ColumnDefinition
            {
                Width = new GridLength(1, GridUnitType.Star),
                MaxWidth = UiTokens.Size("WpFormPageMaxWidth"),
            },
        };
        _stack = new StackPanel
        {
            Spacing = UiTokens.Space(16),
            Margin = new Thickness(0, 0, UiTokens.Space(4), UiTokens.Space(16)),
        };
        foreach (var card in cards)
        {
            _stack.Children.Add(card);
        }

        Children.Add(_stack);
        _stack.SizeChanged += (_, e) => UpdateMode(e.NewSize.Width);
    }

    private void UpdateMode(double width)
    {
        var breakpoint = UiTokens.Size("WpFormStackBreakpoint");
        var narrow = _narrow ? width < breakpoint + BreakpointMargin : width < breakpoint;
        if (narrow == _narrow)
        {
            return;
        }

        _narrow = narrow;
        foreach (var row in this.GetLogicalDescendants().OfType<FormRow>())
        {
            row.SetNarrow(narrow);
        }
    }
}
