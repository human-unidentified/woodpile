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

    private const double FirstLaneX = 18.0;
    private const double LaneSpacing = 18.0;
    private const double CircleRadius = 4.0;

    private static readonly IBrush[] LaneBrushes =
    [
        new SolidColorBrush(Color.Parse("#2563EB")),
        new SolidColorBrush(Color.Parse("#EA580C")),
        new SolidColorBrush(Color.Parse("#16A34A")),
        new SolidColorBrush(Color.Parse("#9333EA")),
        new SolidColorBrush(Color.Parse("#0891B2")),
        new SolidColorBrush(Color.Parse("#DB2777")),
    ];

    private static readonly IPen[] LanePens =
    [
        new Pen(LaneBrushes[0], 2.0),
        new Pen(LaneBrushes[1], 2.0),
        new Pen(LaneBrushes[2], 2.0),
        new Pen(LaneBrushes[3], 2.0),
        new Pen(LaneBrushes[4], 2.0),
        new Pen(LaneBrushes[5], 2.0),
    ];

    static CommitGraphControl()
    {
        AffectsRender<CommitGraphControl>(GraphProperty, IsHeadProperty);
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

    public override void Render(DrawingContext context)
    {
        var row = Graph;
        if (row is null)
        {
            return;
        }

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
                    context.DrawLine(LanePens[LaneColor(lane)], top, commitPoint);
                }
                else
                {
                    context.DrawLine(LanePens[LaneColor(lane)], top, new Point(LaneX(lane), height));
                }
            }
            else if (Contains(row.BottomLanes, lane))
            {
                context.DrawLine(LanePens[LaneColor(lane)], top, new Point(LaneX(lane), height));
            }
            else
            {
                DrawCurve(context, LanePens[LaneColor(lane)], top, commitPoint);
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
                    context.DrawLine(LanePens[LaneColor(lane)], commitPoint, bottom);
                }
            }
            else
            {
                DrawCurve(context, LanePens[LaneColor(lane)], commitPoint, bottom);
            }
        }

        if (IsVisibleLane(commitLane))
        {
            var brush = LaneBrushes[LaneColor(commitLane)];
            if (IsHead)
            {
                var background = ActualThemeVariant == ThemeVariant.Dark
                    ? new SolidColorBrush(Color.Parse("#202020"))
                    : new SolidColorBrush(Color.Parse("#F3F3F3"));
                context.DrawEllipse(background, new Pen(brush, 2.0), commitPoint, CircleRadius, CircleRadius);
            }
            else
            {
                context.DrawEllipse(brush, null, commitPoint, CircleRadius, CircleRadius);
            }
        }
    }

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

    private static int LaneColor(int lane) => ((lane % LaneBrushes.Length) + LaneBrushes.Length) % LaneBrushes.Length;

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
