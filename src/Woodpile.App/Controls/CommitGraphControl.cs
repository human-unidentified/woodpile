using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Woodpile.App.Controls;

public sealed class CommitGraphControl : Control
{
    public static readonly StyledProperty<int> LaneProperty =
        AvaloniaProperty.Register<CommitGraphControl, int>(nameof(Lane));

    public static readonly StyledProperty<int> ActiveLanesProperty =
        AvaloniaProperty.Register<CommitGraphControl, int>(nameof(ActiveLanes), 0b1111);

    private static readonly IBrush[] LaneBrushes =
    [
        new SolidColorBrush(Color.Parse("#2563EB")),
        new SolidColorBrush(Color.Parse("#EA580C")),
        new SolidColorBrush(Color.Parse("#16A34A")),
        new SolidColorBrush(Color.Parse("#9333EA")),
    ];

    private static readonly IPen[] LanePens =
    [
        new Pen(LaneBrushes[0], 2.0),
        new Pen(LaneBrushes[1], 2.0),
        new Pen(LaneBrushes[2], 2.0),
        new Pen(LaneBrushes[3], 2.0),
    ];

    static CommitGraphControl()
    {
        AffectsRender<CommitGraphControl>(LaneProperty, ActiveLanesProperty);
    }

    public int Lane
    {
        get => GetValue(LaneProperty);
        set => SetValue(LaneProperty, value);
    }

    public int ActiveLanes
    {
        get => GetValue(ActiveLanesProperty);
        set => SetValue(ActiveLanesProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        const double firstLaneX = 18.0;
        const double laneSpacing = 18.0;
        const double radius = 4.0;

        var height = Bounds.Height;
        var active = ActiveLanes;

        for (var lane = 0; lane < LaneBrushes.Length; lane++)
        {
            if ((active & (1 << lane)) == 0)
            {
                continue;
            }

            var x = firstLaneX + (lane * laneSpacing);
            // Extend slightly past the row edges so neighbouring rows overlap and never show a seam at fractional DPI.
            context.DrawLine(LanePens[lane], new Point(x, -1), new Point(x, height + 1));
        }

        var commitLane = Math.Clamp(Lane, 0, LaneBrushes.Length - 1);
        var centerX = firstLaneX + (commitLane * laneSpacing);
        context.DrawEllipse(LaneBrushes[commitLane], null, new Point(centerX, height / 2), radius, radius);
    }
}
