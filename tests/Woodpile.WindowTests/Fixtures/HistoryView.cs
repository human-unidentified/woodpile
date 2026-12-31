using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;

namespace Woodpile.WindowTests.Fixtures;

/// <summary>Reads what the history list shows on the screen.</summary>
internal sealed class HistoryView(WindowDriver driver)
{
    private readonly ListBox _list = driver.Find<ListBox>("HistoryList");

    public IReadOnlyList<ListBoxItem> Rows => _list.GetRealizedContainers()
        .OfType<ListBoxItem>()
        .Where(row => row.IsVisible && Top(row) > -row.Bounds.Height && Top(row) < _list.Bounds.Height)
        .OrderBy(Top)
        .ToList();

    /// <summary>Rows whose whole height is inside the list viewport, so their center is a safe click point.</summary>
    public IReadOnlyList<ListBoxItem> FullyVisibleRows => Rows.Where(IsFullyVisible).ToList();

    /// <summary>The first row in view with its position, and the selected commit.</summary>
    public string Place => Rows is [var first, ..]
        ? $"{Subject(first)} at {Top(first):0}, selected {driver.Tab.CommitDetails.SelectedCommit?.Subject ?? "nothing"}, "
            + $"marked {string.Join(", ", _list.SelectedItems!.OfType<HistoryRow>().Select(row => row.Subject))}"
        : "no rows";

    public static string Subject(ListBoxItem row) => ((HistoryRow)row.DataContext!).Subject;

    public static Control ViewOf(ListBoxItem row) => row.GetVisualDescendants().OfType<ContentPresenter>().First().Child!;

    public static IReadOnlyList<string?> TextsOf(ListBoxItem row) =>
        ViewOf(row).GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text).ToList();

    public int IndexOf(ListBoxItem row) => _list.IndexFromContainer(row);

    public bool IsFullyVisible(ListBoxItem row)
    {
        var top = Top(row);
        return row.IsVisible && top >= -0.5 && top + row.Bounds.Height <= _list.Bounds.Height + 0.5;
    }

    /// <summary>Clicks inside the visible part of a row, even when its center is clipped by the list viewport.</summary>
    public void Click(ListBoxItem row) =>
        WindowDriver.ClickAt(row, () => ClickPoint(row));

    private Point ClickPoint(ListBoxItem row)
    {
        var top = Top(row);
        var visibleTop = Math.Max(top, 0);
        var visibleBottom = Math.Min(top + row.Bounds.Height, _list.Bounds.Height);
        if (visibleBottom <= visibleTop)
        {
            throw new InvalidOperationException($"The history row '{Subject(row)}' is not visible in the list.");
        }

        var window = WindowDriver.WindowOf(_list);
        return _list.TranslatePoint(
            new Point(_list.Bounds.Width / 2, (visibleTop + visibleBottom) / 2),
            window) ?? throw new InvalidOperationException("The history list is not in its window.");
    }

    /// <summary>Selects a row in the middle of the history and moves it out of view.</summary>
    public async Task GoToAPlaceAwayFromTheSelectionAsync()
    {
        await PageDownAsync(pages: 3);
        var rows = FullyVisibleRows;
        Click(rows[Math.Min(5, rows.Count - 1)]);
        await PageDownAsync(pages: 2);
        Assert.DoesNotContain(driver.Tab.CommitDetails.SelectedCommit!.Subject, Rows.Select(Subject));
    }

    public async Task PageDownAsync(int pages)
    {
        if (!_list.IsKeyboardFocusWithin)
        {
            Click(FullyVisibleRows[0]);
            // A flaky failure: without this check it shows only later, as a PageDown that does nothing.
            Assert.True(_list.IsKeyboardFocusWithin, $"The click gave the history list no keyboard focus. {driver.Diagnostics()}");
        }

        for (var page = 0; page < pages; page++)
        {
            var top = IndexOf(Rows[0]);
            driver.Press(PhysicalKey.PageDown);
            await driver.WaitForAsync(() => IndexOf(Rows[0]) > top, () => Place);
        }
    }

    private double Top(ListBoxItem row) => row.TranslatePoint(default, _list)?.Y ?? double.NegativeInfinity;
}
