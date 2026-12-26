using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

/// <summary>The button of the diff options, and what the Changes view refuses while an option is on.</summary>
[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DiffOptionsWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task OptionFromTheKeyboard_IsSaved_AndLineActionsAreRefused()
    {
        using var repo = new TempRepo();
        repo.Run("config", "core.autocrlf", "false");
        repo.WriteFile("a.txt", "one\ntwo\n");
        repo.Commit("Add a file");
        repo.WriteFile("a.txt", "one  \nTWO\n");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            tab.ShowWorkspace(changes: true);
            await driver.WaitForAsync(() => tab.UnstagedChanges.Count == 1);
            driver.Find<ListBox>("UnstagedChangesList").SelectedIndex = 0;
            var view = driver.Find<DiffViewControl>("ChangesDiffView");
            await driver.WaitForAsync(() => tab.ChangesDiffLines is not null && view.HasDrawnItsLines);
            Assert.Null(view.HunkActionsBlockedReason);
            var button = OptionsButton(driver.Find<DiffToolbar>("ChangesDiffToolbar"));
            Assert.Equal("Diff options", Avalonia.Automation.AutomationProperties.GetName(button));

            Assert.True(button.Focus(NavigationMethod.Tab));
            driver.Press(PhysicalKey.Space);
            var flyout = (Flyout)button.Flyout!;
            var options = ((Panel)flyout.Content!).Children.OfType<CheckBox>().ToList();
            await driver.WaitForAsync(() => options[0].IsFocused);
            driver.Press(PhysicalKey.Tab);
            driver.Press(PhysicalKey.Space);
            await driver.WaitForAsync(() => driver.ViewModel.Diff.IgnoreWhitespaceChanges);
            driver.Press(PhysicalKey.Escape);
            await driver.WaitForAsync(() => !flyout.IsOpen);

            await driver.WaitForAsync(() => tab.ChangesDiffLines?.Any(line => line.Text == "TWO") == true && tab.CaptureShownDiff() is not null);
            Assert.False(driver.ViewModel.Diff.IgnoreLineEndingChanges);
            Assert.Contains("on", button.Classes);
            Assert.Equal("Diff options, some changes are hidden", Avalonia.Automation.AutomationProperties.GetName(button));
            Assert.Equal("Diff options. Some changes are hidden.", ToolTip.GetTip(button));
            Assert.Equal(PartialChangeOps.HiddenChangesReason, view.HunkActionsBlockedReason);
            Assert.Contains(
                "\"diffIgnoreWhitespace\": true",
                File.ReadAllText(Path.Combine(HeadlessApp.ProfileFolder, "settings.json")),
                StringComparison.OrdinalIgnoreCase);

            // Enter on a selected line stages nothing and says why.
            var canvas = view.GetVisualDescendants().OfType<Control>()
                .First(control => control.Focusable && control.GetType().DeclaringType == typeof(DiffViewControl));
            Assert.True(canvas.Focus());
            driver.Press(PhysicalKey.ArrowDown);
            driver.Press(PhysicalKey.ArrowDown);
            driver.Press(PhysicalKey.ArrowDown, Avalonia.Input.RawInputModifiers.Shift);
            driver.Press(PhysicalKey.Enter);
            await driver.WaitForAsync(() => driver.ViewModel.StatusMessage == PartialChangeOps.HiddenChangesReason);
            await driver.WaitForIdleAsync();
            Assert.Empty(repo.Run("diff", "--cached").StandardOutput);

            var stage = driver.Find<WrapPanel>("ChangesDiffActions").Children.OfType<Button>()
                .Single(candidate => Equals(candidate.Content, tab.SelectedChangeActionLabel));
            stage.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await driver.WaitForAsync(() => tab.StagedChanges.Count == 1);
            await driver.WaitForIdleAsync();
            Assert.Equal("one  \nTWO\n", repo.Run("show", ":a.txt").StandardOutput);
        });
    }

    [Fact]
    public async Task LinkOfAFileWithOnlyHiddenChanges_ShowsThem()
    {
        using var repo = new TempRepo();
        repo.Run("config", "core.autocrlf", "false");
        repo.WriteFile("a.txt", "one\ntwo\n");
        repo.Commit("Add a file");
        repo.WriteFile("a.txt", "one\r\ntwo\r\n");
        await app.RunAsync(async driver =>
        {
            driver.ViewModel.Diff.IgnoreLineEndingChanges = true;
            var tab = await driver.OpenAsync(repo, commits: 1);
            tab.ShowWorkspace(changes: true);
            await driver.WaitForAsync(() => tab.UnstagedChanges.Count == 1);
            driver.Find<ListBox>("UnstagedChangesList").SelectedIndex = 0;
            await driver.WaitForAsync(() => tab.ChangesDiffHiddenNotice is not null);
            var link = await ShownLinkAsync(driver);

            link.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            await driver.WaitForAsync(() => tab.ChangesDiffLines is { Count: > 0 });
            Assert.False(driver.ViewModel.Diff.HidesChanges);
            Assert.Null(tab.ChangesDiffHiddenNotice);
            Assert.False(link.IsEffectivelyVisible);
        });
    }

    [Fact]
    public async Task SwitchInTheDiffHeader_ChangesTheViewOfTheDiff()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("Add a file");
        await app.RunAsync(async driver =>
        {
            driver.ViewModel.Diff.Mode = DiffViewMode.Inline;
            await driver.OpenAsync(repo, commits: 1);
            var pane = driver.Find<DiffPane>("DiffGrid");
            var view = pane.FindControl<DiffViewControl>("DiffView")!;
            var toggles = pane.GetVisualDescendants().OfType<ToggleButton>().ToList();
            var sideBySide = toggles.Single(toggle => Equals(toggle.Content, "Side by side"));
            var inline = toggles.Single(toggle => Equals(toggle.Content, "Inline"));

            sideBySide.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            Assert.Equal(DiffViewMode.SideBySide, driver.ViewModel.Diff.Mode);
            Assert.Equal(DiffViewMode.SideBySide, view.Mode);
            Assert.True(sideBySide.IsChecked);
            Assert.False(inline.IsChecked);

            inline.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            Assert.Equal(DiffViewMode.Inline, view.Mode);

            driver.ViewModel.Diff.Font = driver.ViewModel.Diff.Font with { Size = 17 };

            Assert.Equal(17, view.DiffFontSize);
            Assert.Equal(driver.ViewModel.Diff.Font.ToTypeface(), view.DiffTypeface);
            Assert.Same(driver.ViewModel.Diff, pane.GetVisualDescendants().OfType<HiddenChangesNotice>().Single().Display);
        });
    }

    private static Button OptionsButton(DiffToolbar toolbar) => toolbar.Children.OfType<Button>().Single(button => button.Name == "OptionsButton");

    private static async Task<Button> ShownLinkAsync(WindowDriver driver)
    {
        IEnumerable<Button> Links() => driver.Window.GetVisualDescendants().OfType<HiddenChangesNotice>()
            .SelectMany(notice => notice.GetVisualDescendants().OfType<Button>())
            .Where(button => button.IsEffectivelyVisible);
        await driver.WaitForAsync(() => Links().Any());
        return Links().Single();
    }
}
