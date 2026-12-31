using Avalonia.Controls;
using Avalonia.Input;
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

    private static Button ButtonWithText(Window dialog, string text) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(button => button.Content is string content && content == text);
}
