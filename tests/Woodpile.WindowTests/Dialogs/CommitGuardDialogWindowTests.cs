using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.App.Views;
using Woodpile.Git.Model;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class CommitGuardDialogWindowTests(HeadlessApp app)
{
    private static readonly CommitGuardReport Report = new(
        [new CommitGuardFinding("aws-access-key", "AWS access key ID", "src/settings.json", 3, "AKIA••••TB", "1")],
        string.Empty);

    [Fact]
    public async Task EnterNeverCommits_AndCancelHasTheFocus()
    {
        await app.RunAsync(async driver =>
        {
            var dialog = new CommitGuardDialog(new CommitGuardDialogRequest(Report));
            var result = dialog.ShowDialog<CommitGuardDialogResult?>(driver.Window);
            try
            {
                await driver.WaitForDialogAsync<CommitGuardDialog>();
                var cancel = ButtonWithText(dialog, "Cancel");
                var commit = ButtonWithText(dialog, "Commit anyway");
                await driver.WaitForAsync(() => cancel.IsFocused);
                Assert.True(cancel.IsDefault);
                Assert.False(ButtonWithText(dialog, "Do not warn again").IsEnabled);
                Assert.Contains(
                    dialog.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Text == "src/settings.json:3");

                commit.Focus(NavigationMethod.Tab);
                WindowDriver.Press(dialog, PhysicalKey.Enter);
                Assert.True(dialog.IsVisible);

                cancel.Focus(NavigationMethod.Tab);
                WindowDriver.Press(dialog, PhysicalKey.Enter);
                Assert.Null(await result);
            }
            finally
            {
                if (dialog.IsVisible)
                {
                    dialog.Close(null);
                }
            }
        });
    }

    [Fact]
    public async Task SelectedRow_GetsNoMoreWarnings()
    {
        await app.RunAsync(async driver =>
        {
            var dialog = new CommitGuardDialog(new CommitGuardDialogRequest(Report));
            var result = dialog.ShowDialog<CommitGuardDialogResult?>(driver.Window);
            try
            {
                await driver.WaitForDialogAsync<CommitGuardDialog>();
                var allow = ButtonWithText(dialog, "Do not warn again");

                dialog.GetVisualDescendants().OfType<ListBox>().Single().SelectedIndex = 0;
                Assert.True(allow.IsEnabled);
                WindowDriver.ClickAtOnce(allow);

                Assert.Equal(Report.Findings[0], (await result)?.Allow);
            }
            finally
            {
                if (dialog.IsVisible)
                {
                    dialog.Close(null);
                }
            }
        });
    }

    [Theory]
    [InlineData(false, PhysicalKey.Enter)]
    [InlineData(false, PhysicalKey.Escape)]
    [InlineData(true, PhysicalKey.Enter)]
    [InlineData(true, PhysicalKey.Escape)]
    public async Task QuestionOfACommit_KeepsTheFocus_AndTheKeyCancels(bool byShortcut, PhysicalKey key)
    {
        using var repo = HistoryRepo.Create(1);
        // The fake key is built from parts, so no scanner reads it from this file.
        repo.WriteFile("settings.json", "id = AKIA" + "Q7F3ZK9PLM2XWVTB");
        repo.Run("add", "settings.json");

        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            driver.Press(PhysicalKey.G, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
            tab.CommitMessage = "Change";
            var box = driver.Find<TextBox>("CommitMessageBox");
            var commit = driver.Window.GetVisualDescendants().OfType<Button>()
                .Single(button => Equals(button.Content, tab.CommitButtonText));
            await driver.WaitForAsync(() => tab.CanCommit && commit.IsEffectivelyEnabled && commit.Bounds.Width > 0);
            var opened = 0;
            using var openings = Window.WindowOpenedEvent.AddClassHandler<CommitGuardDialog>((_, _) => opened++);
            // The headless platform gives the dialog its focus back later, and Windows does not. So watch the main window.
            var stolen = new List<object?>();
            driver.Window.AddHandler(InputElement.GotFocusEvent, OnFocus, handledEventsToo: true);

            Control start = byShortcut ? box : commit;
            if (byShortcut)
            {
                box.Focus();
                driver.Press(PhysicalKey.Enter, WindowDriver.PlatformModifier);
            }
            else
            {
                WindowDriver.Click(commit);
            }

            var dialog = await driver.WaitForDialogAsync<CommitGuardDialog>();
            // The closed progress sheet gives the focus back with a posted call.
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(stolen);
            Assert.True(ButtonWithText(dialog, "Cancel").IsFocused);

            WindowDriver.Press(dialog, key);

            await driver.WaitForAsync(() => !dialog.IsVisible && start.IsFocused);
            Assert.Equal(1, opened);
            Assert.Equal("Change", tab.CommitMessage);
            driver.Window.RemoveHandler(InputElement.GotFocusEvent, OnFocus);

            void OnFocus(object? sender, RoutedEventArgs e)
            {
                if (driver.Window.OwnedWindows.Count > 0)
                {
                    stolen.Add(e.Source);
                }
            }
        });

        Assert.Equal("1", repo.Run("rev-list", "--count", "HEAD").StandardOutput.Trim());
    }

    private static Button ButtonWithText(Window dialog, string text) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(button => button.Content is string content && content == text);
}
