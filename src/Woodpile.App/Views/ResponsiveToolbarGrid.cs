using Avalonia;
using Avalonia.Controls;
using Woodpile.App.Themes;

namespace Woodpile.App.Views;

/// <summary>
/// The main toolbar layout. It keeps the left and right groups on one row while they fit, and moves the
/// right group to a second row when the window is too narrow for both.
/// </summary>
public sealed class ResponsiveToolbarGrid : Grid
{
    private Control? _left;
    private Control? _right;
    private bool _twoRows;

    public ResponsiveToolbarGrid()
    {
        SizeChanged += (_, _) => UpdateRows();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (Children.Count != 2)
        {
            return;
        }

        _left = Children[0];
        _right = Children[1];
        _left.SizeChanged += OnChildSizeChanged;
        _right.SizeChanged += OnChildSizeChanged;
        UpdateRows();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_left is not null)
        {
            _left.SizeChanged -= OnChildSizeChanged;
        }

        if (_right is not null)
        {
            _right.SizeChanged -= OnChildSizeChanged;
        }

        _left = null;
        _right = null;
    }

    private void OnChildSizeChanged(object? sender, SizeChangedEventArgs e) => UpdateRows();

    private void UpdateRows()
    {
        if (_left is null || _right is null || Bounds.Width <= 0)
        {
            return;
        }

        var needed = _left.DesiredSize.Width + _right.DesiredSize.Width + UiTokens.Space(8);
        var twoRows = needed > Bounds.Width;
        if (twoRows == _twoRows)
        {
            return;
        }

        _twoRows = twoRows;
        if (twoRows)
        {
            RowDefinitions = new RowDefinitions
            {
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition { Height = GridLength.Auto },
            };
            ColumnDefinitions = new ColumnDefinitions
            {
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
            };
            _left.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
            _right.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right;
            Grid.SetRow(_left, 0);
            Grid.SetColumn(_left, 0);
            Grid.SetRow(_right, 1);
            Grid.SetColumn(_right, 0);
            _right.Margin = new Thickness(0, UiTokens.Space(4), 0, 0);
        }
        else
        {
            RowDefinitions = new RowDefinitions
            {
                new RowDefinition { Height = GridLength.Auto },
            };
            ColumnDefinitions = new ColumnDefinitions
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = GridLength.Auto },
            };
            _left.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
            _right.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
            Grid.SetRow(_left, 0);
            Grid.SetColumn(_left, 0);
            Grid.SetRow(_right, 0);
            Grid.SetColumn(_right, 2);
            _right.Margin = default;
        }
    }
}
