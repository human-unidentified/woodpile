using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Woodpile.App.Views;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ConfirmDialogWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task Confirm_WhenTheReadThrows_ShowsAnErrorAndStaysOpen()
    {
        await app.RunAsync(async driver =>
        {
            var failNextRead = false;
            Task<string?> ReadBlockedReason(bool _)
            {
                if (failNextRead)
                {
                    failNextRead = false;
                    throw new InvalidOperationException("The read failed.");
                }

                return Task.FromResult<string?>(null);
            }

            var dialog = new ConfirmDialog(
                "Confirm test",
                "Proceed with the test action?",
                null,
                "Proceed",
                dangerous: false,
                option: new ConfirmOption("Test option", "Test option tooltip.", "Test option warning."),
                readBlockedReason: ReadBlockedReason);
            var result = dialog.ShowDialog<bool>(driver.Window);
            try
            {
                var shown = await driver.WaitForDialogAsync<ConfirmDialog>();
                Assert.Same(dialog, shown);

                var confirmButton = ButtonWithText(dialog, "Proceed");
                var option = dialog.GetVisualDescendants().OfType<CheckBox>().Single();
                await driver.WaitForAsync(() => confirmButton.IsEffectivelyEnabled && option.IsEffectivelyEnabled);

                failNextRead = true;
                WindowDriver.ClickAtOnce(confirmButton);

                await driver.WaitForAsync(() => dialog.OwnedWindows.OfType<ErrorDialog>().Any());
                var error = dialog.OwnedWindows.OfType<ErrorDialog>().Single();
                Assert.Equal("Confirm test failed", error.Title);
                Assert.Contains(
                    error.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Text?.Contains("did not finish", StringComparison.Ordinal) == true);

                Assert.True(dialog.IsVisible);
                Assert.False(result.IsCompleted);
                Assert.True(confirmButton.IsEnabled);
                Assert.True(option.IsEnabled);

                error.Close();
                await driver.WaitForAsync(() => !dialog.OwnedWindows.OfType<ErrorDialog>().Any());
                await driver.WaitForAsync(() => confirmButton.IsEffectivelyEnabled && option.IsEffectivelyEnabled);

                Assert.True(dialog.IsVisible);
                Assert.False(result.IsCompleted);

                WindowDriver.ClickAtOnce(ButtonWithText(dialog, "Cancel"));
                Assert.False(await result);
            }
            finally
            {
                foreach (var error in dialog.OwnedWindows.OfType<ErrorDialog>().ToList())
                {
                    error.Close();
                }

                if (dialog.IsVisible)
                {
                    dialog.Close(false);
                }
            }
        });
    }

    private static Button ButtonWithText(Window dialog, string text) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(button => button.Content is string content && content == text);
}
