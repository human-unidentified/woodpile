using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

/// <summary>What the diff pane of Changes does while it still shows the file that was selected before.</summary>
[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class SyntaxDiffActionsWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task StageDiscardAndDiffKey_DoNothing_WhileTheDiffOfTheOtherFileShows()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.cs", "int first = 1;\n");
        repo.WriteFile("b.cs", "int second = 1;\n");
        repo.Commit("Add files");
        repo.WriteFile("a.cs", "int first = 2;\n");
        repo.WriteFile("b.cs", "int second = 2;\n");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            tab.ShowWorkspace(changes: true);
            await driver.WaitForAsync(() => tab.UnstagedChanges.Count == 2);
            var list = driver.Find<ListBox>("UnstagedChangesList");
            var view = driver.Find<DiffViewControl>("ChangesDiffView");
            list.SelectedIndex = 0;
            await driver.WaitForAsync(() => tab.ChangesDiffLines is not null && view.HasDrawnItsLines);
            var buttons = driver.Find<WrapPanel>("ChangesDiffActions").Children.OfType<Button>().ToList();
            var stage = buttons.Single(button => Equals(button.Content, tab.SelectedChangeActionLabel));
            var discard = buttons.Single(button => Equals(button.Content, tab.SelectedDiscardActionLabel));
            var canvas = view.GetVisualDescendants().OfType<Control>()
                .First(control => control.Focusable && control.GetType().DeclaringType == typeof(DiffViewControl));
            Assert.True(canvas.Focus());

            // All of this runs in one turn of the UI thread, so the diff of b.cs cannot be here yet.
            list.SelectedIndex = 1;
            Assert.Equal("a.cs", tab.ChangesDiffHeader);
            Assert.True(stage.IsEffectivelyEnabled);
            Assert.True(discard.IsEffectivelyEnabled);
            stage.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            discard.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            canvas.RaiseEvent(DiffToolKey());

            await driver.WaitForAsync(() => tab.ChangesDiffHeader == "b.cs" && tab.ChangesDiffLines is not null);
            await driver.WaitForIdleAsync();
            Assert.Empty(driver.Window.OwnedWindows);
            Assert.Empty(repo.Run("diff", "--cached", "--name-only").StandardOutput);
            Assert.Equal("int second = 2;\n", File.ReadAllText(Path.Combine(repo.RepoPath, "b.cs")));

            // Now the pane shows b.cs, and the same key and buttons act on it.
            Assert.True(canvas.Focus());
            canvas.RaiseEvent(DiffToolKey());
            var settings = await driver.WaitForDialogAsync<SettingsDialog>();
            settings.Close();
            await driver.WaitForAsync(() => driver.Window.OwnedWindows.Count == 0);

            discard.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var confirm = await driver.WaitForDialogAsync<ConfirmDialog>();
            Assert.Contains("b.cs", string.Join(' ', confirm.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text)), StringComparison.Ordinal);
            WindowDriver.Press(confirm, PhysicalKey.Escape);
            await driver.WaitForAsync(() => driver.Window.OwnedWindows.Count == 0);

            stage.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await driver.WaitForAsync(() => tab.StagedChanges.Count == 1);
            Assert.Equal("b.cs", tab.StagedChanges[0].Path);
        });
    }

    private static KeyEventArgs DiffToolKey() => new()
    {
        RoutedEvent = InputElement.KeyDownEvent,
        Key = Key.D,
        KeyModifiers = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control,
    };
}
