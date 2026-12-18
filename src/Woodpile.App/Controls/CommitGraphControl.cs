using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Woodpile.Core.Graph;

namespace Woodpile.App.Controls;

public sealed class CommitGraphControl : Control
{
    public static readonly StyledProperty<GraphRow?> GraphProperty =
        AvaloniaProperty.Register<CommitGraphControl, GraphRow?>(nameof(Graph));

    public static readonly StyledProperty<bool> IsHeadProperty =
        AvaloniaProperty.Register<CommitGraphControl, bool>(nameof(IsHead));

    private const double FirstLaneX = 12.0;
    private const double LaneSpacing = 14.0;
    private const double CircleRadius = 5.0;
    private const double TrailingGap = 10.0;
    private const int LaneCount = 6;

    private readonly IBrush[] _laneBrushes = new IBrush[LaneCount];
    private readonly IPen[] _lanePens = new IPen[LaneCount];
    private IBrush _headBackground = Brushes.Transparent;
    private bool? _cachedDarkTheme;

    static CommitGraphControl()
    {
        AffectsRender<CommitGraphControl>(GraphProperty, IsHeadProperty);
    }

    public CommitGraphControl()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public GraphRow? Graph
    {
        get => GetValue(GraphProperty);
        set => SetValue(GraphProperty, value);
    }

    public bool IsHead
    {
        get => GetValue(IsHeadProperty);
        set => SetValue(IsHeadProperty, value);
    }

    public static double RequiredWidthForMaxLane(int maxLane)
    {
        var lane = Math.Max(0, maxLane);
        return FirstLaneX + (lane * LaneSpacing) + CircleRadius + TrailingGap;
    }

    public override void Render(DrawingContext context)
    {
        var row = Graph;
        if (row is null)
        {
            return;
        }

        RefreshTheme();

        using var clip = context.PushClip(new Rect(Bounds.Size));
        var height = Bounds.Height;
        var centerY = height / 2;
        var commitLane = row.Lane;
        var commitPoint = new Point(LaneX(commitLane), centerY);

        foreach (var lane in row.TopLanes)
        {
            if (IsVisibleLane(lane) is false)
            {
                continue;
            }

            var top = new Point(LaneX(lane), 0);
            if (lane == commitLane)
            {
                if (bottomContains(row, lane) is false)
                {
                    context.DrawLine(_lanePens[LaneColor(lane)], top, commitPoint);
                }
                else
                {
                    context.DrawLine(_lanePens[LaneColor(lane)], top, new Point(LaneX(lane), height));
                }
            }
            else if (Contains(row.BottomLanes, lane))
            {
                context.DrawLine(_lanePens[LaneColor(lane)], top, new Point(LaneX(lane), height));
            }
            else
            {
                DrawCurve(context, _lanePens[LaneColor(lane)], top, commitPoint);
            }
        }

        foreach (var lane in row.BottomLanes)
        {
            if (IsVisibleLane(lane) is false)
            {
                continue;
            }

            var bottom = new Point(LaneX(lane), height);
            if (Contains(row.TopLanes, lane))
            {
                continue;
            }

            if (lane == commitLane)
            {
                if (Contains(row.TopLanes, lane) is false)
                {
                    context.DrawLine(_lanePens[LaneColor(lane)], commitPoint, bottom);
                }
            }
            else
            {
                DrawCurve(context, _lanePens[LaneColor(lane)], commitPoint, bottom);
            }
        }

        if (IsVisibleLane(commitLane))
        {
            var lane = LaneColor(commitLane);
            var fill = IsHead ? _headBackground : _laneBrushes[lane];
            context.DrawEllipse(fill, _lanePens[lane], commitPoint, CircleRadius, CircleRadius);
        }
    }

    private void RefreshTheme()
    {
        var dark = ActualThemeVariant == ThemeVariant.Dark;
        if (_cachedDarkTheme == dark)
        {
            return;
        }

        _cachedDarkTheme = dark;
        for (var i = 0; i < LaneCount; i++)
        {
            var brush = FindBrush($"WpLane{i}Brush", Brushes.Gray);
            _laneBrushes[i] = brush;
            _lanePens[i] = new Pen(brush, 2.0);
        }

        _headBackground = FindBrush("WpCardBrush", Brushes.Transparent);
    }

    private IBrush FindBrush(string key, IBrush fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush
            ? brush
            : fallback;

    private static bool bottomContains(GraphRow row, int lane) => Contains(row.BottomLanes, lane);

    private bool IsVisibleLane(int lane)
    {
        var x = LaneX(lane);
        return x >= 0 && x <= Bounds.Width;
    }

    private static bool Contains(IReadOnlyList<int> lanes, int lane)
    {
        for (var i = 0; i < lanes.Count; i++)
        {
            if (lanes[i] == lane)
            {
                return true;
            }
        }

        return false;
    }

    private static double LaneX(int lane) => FirstLaneX + (lane * LaneSpacing);

    private static int LaneColor(int lane) => ((lane % LaneCount) + LaneCount) % LaneCount;

    private static void DrawCurve(DrawingContext context, IPen pen, Point start, Point end)
    {
        var geometry = new StreamGeometry();
        using (var geometryContext = geometry.Open())
        {
            geometryContext.BeginFigure(start, isFilled: false);
            var middleY = (start.Y + end.Y) / 2;
            geometryContext.CubicBezierTo(
                new Point(start.X, middleY),
                new Point(end.X, middleY),
                end);
            geometryContext.EndFigure(false);
        }

        context.DrawGeometry(null, pen, geometry);
    }
}
