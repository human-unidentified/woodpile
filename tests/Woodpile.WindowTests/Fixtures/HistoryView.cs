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

    /// <summary>The first row in view with its position, and the selected commit.</summary>
    public string Place => Rows is [var first, ..]
        ? $"{Subject(first)} at {Top(first):0}, selected {driver.Tab.SelectedCommit?.Subject ?? "nothing"}, "
            + $"marked {string.Join(", ", _list.SelectedItems!.OfType<HistoryRow>().Select(row => row.Subject))}"
        : "no rows";

    public static string Subject(ListBoxItem row) => ((HistoryRow)row.DataContext!).Subject;

    public static Control ViewOf(ListBoxItem row) => row.GetVisualDescendants().OfType<ContentPresenter>().First().Child!;

    public static IReadOnlyList<string?> TextsOf(ListBoxItem row) =>
        ViewOf(row).GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text).ToList();

    public int IndexOf(ListBoxItem row) => _list.IndexFromContainer(row);

    /// <summary>Selects a row in the middle of the history and moves it out of view.</summary>
    public async Task GoToAPlaceAwayFromTheSelectionAsync()
    {
        await PageDownAsync(pages: 3);
        WindowDriver.Click(Rows[5]);
        await PageDownAsync(pages: 2);
        Assert.DoesNotContain(driver.Tab.SelectedCommit!.Subject, Rows.Select(Subject));
    }

    public async Task PageDownAsync(int pages)
    {
        if (!_list.IsKeyboardFocusWithin)
        {
            WindowDriver.Click(Rows[0]);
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
