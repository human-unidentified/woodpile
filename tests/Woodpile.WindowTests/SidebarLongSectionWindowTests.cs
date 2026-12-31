using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class SidebarLongSectionWindowTests(HeadlessApp app)
{
    private const int Rows = 200;

    [Fact]
    public async Task WorktreeAndSubmoduleSections_WithManyEntries_BuildOnlyRowsNearTheView()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");

        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            tab.WorktreeList.Submodules = new ObservableCollection<SubmoduleItem>(
                Enumerable.Range(0, Rows).Select(i => new SubmoduleItem($"lib-{i}", $"{i:x40}", SubmoduleState.Ok)));
            for (var i = 0; i < Rows; i++)
            {
                tab.WorktreeList.Worktrees.Add(new WorktreeItem($"wt-{i}", isMain: false, $"wt-{i}"));
            }

            driver.ViewModel.SidebarWorktreesExpanded = true;
            driver.ViewModel.SidebarSubmodulesExpanded = true;
            driver.Window.UpdateLayout();

            var rows = driver.Window.GetVisualDescendants().OfType<Button>().Select(button => button.DataContext).ToList();
            Assert.InRange(rows.OfType<WorktreeItem>().Count(), 1, Rows / 2);
            Assert.InRange(rows.OfType<SubmoduleItem>().Count(), 0, Rows / 2);

            // The last section: Tab leaves the sidebar, and Shift+Tab comes back from outside of it.
            var header = driver.Window.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Tag as string == "Submodules");
            header.Focus(NavigationMethod.Tab);
            driver.Window.UpdateLayout();
            driver.Press(PhysicalKey.Tab);
            await driver.WaitForAsync(() => Focused(driver)?.DataContext is SubmoduleItem { Path: "lib-0" });
            for (var i = 1; i < Rows; i++)
            {
                driver.Press(PhysicalKey.Tab);
                await driver.WaitForAsync(() => Focused(driver)?.DataContext is SubmoduleItem item && item.Path == $"lib-{i}");
            }

            driver.Press(PhysicalKey.Tab);
            await driver.WaitForAsync(() => Focused(driver) is { DataContext: not SubmoduleItem });
            var sidebar = driver.Window.FindControl<Border>("SidebarBorder")!;
            Assert.DoesNotContain(sidebar, Focused(driver)!.GetVisualAncestors());
            driver.Window.FindControl<ScrollViewer>("SidebarScrollViewer")!.ScrollToHome();
            driver.Window.UpdateLayout();
            driver.Press(PhysicalKey.Tab, RawInputModifiers.Shift);
            await driver.WaitForAsync(
                () => Focused(driver)?.DataContext is SubmoduleItem { Path: "lib-199" },
                () => $"Back from outside: {Focused(driver)?.DataContext}.");
        });
    }

    [Fact]
    public async Task StashSection_WithManyEntries_BuildsOnlyRowsNearTheViewAndKeepsTheKeyboardOrder()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");

        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            tab.Stashes = new ObservableCollection<StashItem>(Enumerable.Range(0, Rows).Select(Stash));
            driver.ViewModel.SidebarStashExpanded = true;
            await driver.WaitForAsync(() => Buttons(driver).Any());

            Assert.InRange(Buttons(driver).Count(), 1, Rows / 2);

            Buttons(driver).Single(button => IndexOf(button) == 0).Focus(NavigationMethod.Directional);
            for (var i = 1; i < Rows; i++)
            {
                await PressAndExpect(driver, PhysicalKey.ArrowDown, i);
            }

            driver.Press(PhysicalKey.ArrowDown);
            await driver.WaitForAsync(() => Focused(driver) is { DataContext: not StashItem });
            await PressAndExpect(driver, PhysicalKey.ArrowUp, Rows - 1);
            for (var i = Rows - 2; i >= 0; i--)
            {
                await PressAndExpect(driver, PhysicalKey.ArrowUp, i);
            }

            driver.Press(PhysicalKey.ArrowUp);
            await driver.WaitForAsync(() => Focused(driver) is { DataContext: not StashItem });
            await PressAndExpect(driver, PhysicalKey.ArrowDown, 0);

            for (var i = 1; i < 80; i++)
            {
                await PressAndExpect(driver, PhysicalKey.Tab, i);
            }

            for (var i = 78; i >= 0; i--)
            {
                driver.Press(PhysicalKey.Tab, RawInputModifiers.Shift);
                await driver.WaitForAsync(() => FocusedIndex(driver) == i, () => $"Shift+Tab: row {FocusedIndex(driver)}, not {i}.");
            }

            // Leave at both ends, then come back through the section headers.
            await PressAndExpectOutside(driver, RawInputModifiers.Shift);
            var header = Focused(driver)!;
            var scroll = driver.Window.FindControl<ScrollViewer>("SidebarScrollViewer")!;
            scroll.ScrollToEnd();
            driver.Window.UpdateLayout();
            header.Focus(NavigationMethod.Tab);
            driver.Window.UpdateLayout();
            driver.Press(PhysicalKey.Tab);
            await driver.WaitForAsync(() => FocusedIndex(driver) == 0, () => $"Into the section: row {FocusedIndex(driver)}.");

            for (var i = 1; i < Rows; i++)
            {
                await PressAndExpect(driver, PhysicalKey.Tab, i);
            }

            await PressAndExpectOutside(driver, RawInputModifiers.None);
            var after = Focused(driver)!;
            scroll.ScrollToHome();
            driver.Window.UpdateLayout();
            after.Focus(NavigationMethod.Tab);
            driver.Window.UpdateLayout();
            driver.Press(PhysicalKey.Tab, RawInputModifiers.Shift);
            await driver.WaitForAsync(() => FocusedIndex(driver) == Rows - 1, () => $"Back into the section: row {FocusedIndex(driver)}.");
        });
    }

    private static async Task PressAndExpectOutside(WindowDriver driver, RawInputModifiers modifiers)
    {
        driver.Press(PhysicalKey.Tab, modifiers);
        await driver.WaitForAsync(() => Focused(driver) is { DataContext: not StashItem });
    }

    private static StashItem Stash(int i) =>
        new(new StashEntry($"stash@{{{i}}}", $"{i:x40}", DateTimeOffset.UnixEpoch, $"On main: change {i}"));

    private static async Task PressAndExpect(WindowDriver driver, PhysicalKey key, int index)
    {
        driver.Press(key);
        await driver.WaitForAsync(() => FocusedIndex(driver) == index, () => $"{key}: row {FocusedIndex(driver)}, not {index}.");
    }

    private static IEnumerable<Button> Buttons(WindowDriver driver) =>
        driver.Window.GetVisualDescendants().OfType<Button>().Where(button => button.DataContext is StashItem);

    private static Control? Focused(WindowDriver driver) => driver.Window.FocusManager?.GetFocusedElement() as Control;

    private static int IndexOf(Control row) => int.Parse(((StashItem)row.DataContext!).RefName[7..^1], System.Globalization.CultureInfo.InvariantCulture);

    private static int FocusedIndex(WindowDriver driver) =>
        Focused(driver) is { DataContext: StashItem } row ? IndexOf(row) : -1;
}
