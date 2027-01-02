using Avalonia;
using Avalonia.Controls;
using Woodpile.App.Themes;

namespace Woodpile.App.Views;

public sealed partial class OverflowToolbar : Panel
{
    private static readonly Size Unconstrained = new(double.PositiveInfinity, double.PositiveInfinity);

    // The toolbar declares its three left groups, the tools, and More in that order.
    private StackPanel SyncActions => (StackPanel)Children[0];
    private StackPanel RepositoryActions => (StackPanel)Children[1];
    private StackPanel WorkingCopyActions => (StackPanel)Children[2];
    private StackPanel Tools => (StackPanel)Children[3];
    private ToolbarButton More => (ToolbarButton)Children[4];

    public OverflowToolbar() => ActualThemeVariantChanged += (_, _) => InvalidateMeasure();

    private IEnumerable<ToolbarButton> HiddenRepositoryActions =>
        RepositoryActions.Children.Concat(WorkingCopyActions.Children).OfType<ToolbarButton>()
            .Where(button => !button.IsVisible);

    private IEnumerable<ToolbarButton> HiddenTools =>
        Tools.Children.OfType<ToolbarButton>().Where(button => !button.IsVisible);

    protected override Size MeasureOverride(Size availableSize)
    {
        var sync = MeasureActions(SyncActions);
        var repository = MeasureActions(RepositoryActions);
        var workingCopy = MeasureActions(WorkingCopyActions);
        var tools = MeasureActions(Tools);
        var more = MeasureAction(More);

        var repositoryCount = repository.Length;
        var workingCopyCount = workingCopy.Length;
        var left = GroupWidth(SyncActions, sync, sync.Length);
        var gap = UiTokens.Space(16);
        double LeftWidth() => left
            + (repositoryCount > 0 ? gap + GroupWidth(RepositoryActions, repository, repositoryCount) : 0)
            + (workingCopyCount > 0 ? gap + GroupWidth(WorkingCopyActions, workingCopy, workingCopyCount) : 0);

        var overflow = LeftWidth() + gap + GroupWidth(Tools, tools, tools.Length) > availableSize.Width;
        if (overflow && LeftWidth() + gap + more.Width > availableSize.Width)
        {
            workingCopyCount = 0;
            while (repositoryCount > 0 && LeftWidth() + gap + more.Width > availableSize.Width)
            {
                repositoryCount--;
            }
        }

        ShowActions(RepositoryActions, repositoryCount);
        ShowActions(WorkingCopyActions, workingCopyCount);
        ShowActions(Tools, overflow ? 0 : tools.Length);
        SetVisible(More, overflow);

        foreach (var child in Children)
        {
            child.Measure(Unconstrained);
        }

        var height = new[] { sync, repository, workingCopy, tools }
            .SelectMany(group => group)
            .Max(size => size.Height);
        var rightWidth = overflow ? more.Width : GroupWidth(Tools, tools, tools.Length);
        return new Size(LeftWidth() + gap + rightWidth, Math.Max(height, more.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var x = 0.0;
        foreach (var group in Children.Take(3))
        {
            var width = group.DesiredSize.Width;
            group.Arrange(new Rect(x, 0, width, finalSize.Height));
            if (width > 0)
            {
                x += width + UiTokens.Space(16);
            }
        }

        var right = More.IsVisible ? (Control)More : Tools;
        right.Arrange(new Rect(finalSize.Width - right.DesiredSize.Width, 0, right.DesiredSize.Width, finalSize.Height));
        return finalSize;
    }

    private static Size[] MeasureActions(StackPanel group) => group.Children.Select(MeasureAction).ToArray();

    private static Size MeasureAction(Control button)
    {
        // Avalonia reports a zero desired size for a hidden control. Measure the actual
        // button without adding it back to tab order or waiting for another layout pass.
        var visible = button.IsVisible;
        button.IsVisible = true;
        button.Measure(Unconstrained);
        var size = button.DesiredSize;
        button.IsVisible = visible;
        return size;
    }

    private static double GroupWidth(StackPanel group, Size[] buttons, int count) =>
        buttons.Take(count).Sum(size => size.Width) + Math.Max(0, count - 1) * group.Spacing;

    private static void ShowActions(StackPanel group, int count)
    {
        for (var i = 0; i < group.Children.Count; i++)
        {
            SetVisible((ToolbarButton)group.Children[i], i < count);
        }
    }

    private static void SetVisible(ToolbarButton button, bool visible)
    {
        button.IsVisible = visible;
        button.IsTabStop = visible;
    }
}
