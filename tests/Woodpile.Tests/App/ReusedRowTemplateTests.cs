using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Woodpile.App.Controls;

namespace Woodpile.Tests.App;

public sealed class ReusedRowTemplateTests
{
    private readonly ListBox _list = new();
    private readonly ReusedRowTemplate _template;

    public ReusedRowTemplateTests() =>
        _template = new ReusedRowTemplate(_list, new FuncDataTemplate<string>((_, _) => new Border(), supportsRecycling: true));

    [Fact]
    public void ANewRow_GetsTheViewOfTheRowThatLeft_WithItsOwnData()
    {
        var container = new ContentPresenter();
        var view = Show(container, "first");

        Clear(container);
        var next = Show(container, "second");

        Assert.Same(view, next);
        Assert.Equal("second", next.DataContext);
        Assert.Same(next, container.Child);
    }

    [Fact]
    public void AView_MovesToAnotherContainer()
    {
        var first = new ContentPresenter();
        var view = Show(first, "first");
        Clear(first);

        var second = new ContentPresenter();

        Assert.Same(view, Show(second, "second"));
        Assert.Null(first.Child);
    }

    [Fact]
    public void RowsOnTheScreen_NeverShareAView()
    {
        var left = new ContentPresenter();
        var shown = Show(new ContentPresenter(), "shown");
        var free = Show(left, "left");
        Clear(left);

        var next = Show(new ContentPresenter(), "next");
        var last = Show(new ContentPresenter(), "last");

        Assert.Same(free, next);
        Assert.NotSame(shown, next);
        Assert.NotSame(shown, last);
        Assert.NotSame(next, last);
        Assert.Equal("shown", shown.DataContext);
    }

    [Fact]
    public void NewDataInTheSameRow_KeepsTheView()
    {
        var view = _template.Build("old", null);

        Assert.Same(view, _template.Build("new", view));
        Assert.Equal("new", view!.DataContext);
    }

    [Fact]
    public void TheList_StaysTheLogicalParent()
    {
        var container = new ContentPresenter();
        var view = Show(container, "first");
        Assert.Same(_list, view.Parent);

        Clear(container);
        Assert.Same(_list, view.Parent);

        Show(container, "second");
        Assert.Same(_list, view.Parent);
    }

    [Fact]
    public void AViewUnderThePointer_IsNotReused()
    {
        var container = new ContentPresenter();
        var view = Show(container, "first");
        using var pointer = new Pointer(1, PointerType.Mouse, isPrimary: true);
        view.RaiseEvent(new PointerEventArgs(
            InputElement.PointerEnteredEvent, view, pointer, null, default, 0, PointerPointProperties.None, KeyModifiers.None));
        Assert.True(view.IsPointerOver);

        Clear(container);

        Assert.NotSame(view, Show(container, "second"));
        Assert.Null(view.Parent);
    }

    [Fact]
    public void AResourceChange_DropsTheFreeViews()
    {
        var container = new ContentPresenter();
        var view = Show(container, "first");
        Clear(container);

        _list.Resources["RowHeight"] = 30.0;

        Assert.Null(view.Parent);
        Assert.NotSame(view, Show(container, "second"));
    }

    private Control Show(ContentPresenter container, string row)
    {
        container.ContentTemplate = _template;
        container.Content = row;
        container.UpdateChild();
        return container.Child!;
    }

    // The same steps as ItemsControl.ClearContainerForItemOverride.
    private static void Clear(ContentPresenter container)
    {
        container.ClearValue(ContentPresenter.ContentProperty);
        container.ClearValue(ContentPresenter.ContentTemplateProperty);
    }
}
