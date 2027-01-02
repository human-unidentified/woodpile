using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Woodpile.Git.Model;

namespace Woodpile.App.Controls;

/// <summary>Marks of the changed lines over the scroll bar of a diff: removed lines on the left, added on the right.</summary>
internal sealed class DiffChangeRuler : Control
{
    private const double HalfWidth = 3;
    private const double MinMarkHeight = 2;

    private readonly DiffCanvas _canvas;
    private readonly List<(Rect Place, DiffLineKind Kind)> _drawn = [];

    public DiffChangeRuler(DiffCanvas canvas)
    {
        _canvas = canvas;
        _canvas.RowsChanged += (_, _) => InvalidateVisual();
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        Width = 2 * HalfWidth;
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right;
        // The scroll bar below keeps its clicks.
        IsHitTestVisible = false;
    }

    internal IReadOnlyList<(Rect Place, DiffLineKind Kind)> Drawn => _drawn;

    public override void Render(DrawingContext context)
    {
        _drawn.Clear();
        var height = Bounds.Height;
        var total = _canvas.TotalHeight;

        // A diff that is all on screen needs no map.
        if (total <= height || height <= 0)
        {
            return;
        }

        Draw(context, DiffLineKind.Removed, "WpDangerBrush", 0, height / total);
        Draw(context, DiffLineKind.Added, "WpOkBrush", HalfWidth, height / total);
    }

    private void Draw(DrawingContext context, DiffLineKind kind, string brushKey, double x, double scale)
    {
        var brush = this.TryFindResource(brushKey, ActualThemeVariant, out var found) ? found as IBrush : null;
        var drawnTo = 0.0;
        foreach (var (top, bottom) in _canvas.ChangeRuns(kind))
        {
            var from = Math.Max(drawnTo, top * scale);
            var to = Math.Max(bottom * scale, (top * scale) + MinMarkHeight);

            // Many short runs fall on the same pixels.
            if (to <= from)
            {
                continue;
            }

            var place = new Rect(x, from, HalfWidth, to - from);
            context.DrawRectangle(brush ?? Brushes.Gray, null, place);
            _drawn.Add((place, kind));
            drawnTo = to;
        }
    }
}
