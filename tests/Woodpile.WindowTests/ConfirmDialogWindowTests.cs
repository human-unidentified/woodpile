using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels.Dialogs;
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
                Assert.True(option.IsChecked);
                Assert.True(dialog.IsOptionChecked);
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

    [Fact]
    public async Task OptionWithoutWarning_StartsUncheckedAndShowsNoWarning()
    {
        await app.RunAsync(async driver =>
        {
            var dialog = new ConfirmDialog(
                "Confirm test",
                "Proceed with the test action?",
                null,
                "Proceed",
                dangerous: false,
                option: new ConfirmOption("Test option", "Test option tooltip.", IsChecked: false));
            var result = dialog.ShowDialog<bool>(driver.Window);
            try
            {
                var shown = await driver.WaitForDialogAsync<ConfirmDialog>();
                Assert.Same(dialog, shown);
                var option = dialog.GetVisualDescendants().OfType<CheckBox>().Single();
                Assert.False(option.IsChecked);
                Assert.False(dialog.IsOptionChecked);
                Assert.Equal("Test option tooltip.", ToolTip.GetTip(option));
                var banner = Assert.Single(
                    dialog.GetVisualDescendants().OfType<Border>(),
                    border => border.Classes.Contains("banner"));
                Assert.False(banner.IsVisible);

                option.IsChecked = true;
                Assert.True(dialog.IsOptionChecked);
                Assert.False(banner.IsVisible);

                option.IsChecked = false;
                Assert.False(dialog.IsOptionChecked);
                Assert.False(banner.IsVisible);

                WindowDriver.ClickAtOnce(ButtonWithText(dialog, "Cancel"));
                Assert.False(await result);
            }
            finally
            {
                if (dialog.IsVisible)
                {
                    dialog.Close(false);
                }
            }
        });
    }

    [Fact]
    public async Task DangerousQuestion_EnterOnDangerButton_KeepsItOpen_AndEnterOnCancelCancels()
    {
        await app.RunAsync(async driver =>
        {
            var dialog = new ConfirmDialog(
                "Confirm test",
                "Delete the file?",
                null,
                "Delete",
                dangerous: true);
            var result = dialog.ShowDialog<bool>(driver.Window);
            try
            {
                var shown = await driver.WaitForDialogAsync<ConfirmDialog>();
                Assert.Same(dialog, shown);
                var cancel = ButtonWithText(dialog, "Cancel");
                var danger = ButtonWithText(dialog, "Delete");
                await driver.WaitForAsync(() => cancel.IsFocused);
                Assert.True(cancel.IsDefault);

                WindowDriver.Press(dialog, PhysicalKey.Tab);
                await driver.WaitForAsync(() => danger.IsFocused);

                WindowDriver.Press(dialog, PhysicalKey.Enter);
                Assert.True(dialog.IsVisible);
                Assert.False(result.IsCompleted);
                Assert.True(danger.IsFocused);

                WindowDriver.Press(dialog, PhysicalKey.Tab, RawInputModifiers.Shift);
                await driver.WaitForAsync(() => cancel.IsFocused);

                WindowDriver.Press(dialog, PhysicalKey.Enter);
                Assert.False(await result);
                Assert.False(dialog.IsVisible);
            }
            finally
            {
                if (dialog.IsVisible)
                {
                    dialog.Close(false);
                }
            }
        });
    }

    [Fact]
    public async Task NonDangerousQuestion_EnterConfirms()
    {
        await app.RunAsync(async driver =>
        {
            var dialog = new ConfirmDialog(
                "Confirm test",
                "Proceed with the test action?",
                null,
                "Proceed",
                dangerous: false);
            var result = dialog.ShowDialog<bool>(driver.Window);
            try
            {
                var shown = await driver.WaitForDialogAsync<ConfirmDialog>();
                Assert.Same(dialog, shown);
                var confirm = ButtonWithText(dialog, "Proceed");
                await driver.WaitForAsync(() => confirm.IsFocused);
                Assert.True(confirm.IsDefault);

                WindowDriver.Press(dialog, PhysicalKey.Enter);
                Assert.True(await result);
                Assert.False(dialog.IsVisible);
            }
            finally
            {
                if (dialog.IsVisible)
                {
                    dialog.Close(false);
                }
            }
        });
    }

    [Fact]
    public async Task KeyboardFocus_FramesButtonsWithTheirRoundedCorners()
    {
        await app.RunAsync(async driver =>
        {
            var dialog = new ConfirmDialog(
                "Confirm test",
                "Delete the file?",
                null,
                "Delete",
                dangerous: true);
            var result = dialog.ShowDialog<bool>(driver.Window);
            try
            {
                var shown = await driver.WaitForDialogAsync<ConfirmDialog>();
                Assert.Same(dialog, shown);
                var cancel = ButtonWithText(dialog, "Cancel");
                var delete = ButtonWithText(dialog, "Delete");
                await driver.WaitForAsync(() => cancel.IsFocused && cancel.Classes.Contains(":focus-visible"));

                var cancelAdorner = Assert.IsType<Border>(Assert.Single(AdornersOf(cancel)));
                Assert.Equal(cancel.CornerRadius, cancelAdorner.CornerRadius);
                Assert.Equal(new CornerRadius(2), Assert.IsType<Border>(cancelAdorner.Child).CornerRadius);
                AssertFrameMatchesControl(dialog, cancel, cancelAdorner);

                WindowDriver.Press(dialog, PhysicalKey.Tab);
                await driver.WaitForAsync(() => delete.IsFocused && delete.Classes.Contains(":focus-visible"));
                var deleteAdorner = Assert.IsType<Border>(Assert.Single(AdornersOf(delete)));
                Assert.Equal(delete.CornerRadius, deleteAdorner.CornerRadius);
                AssertFrameMatchesControl(dialog, delete, deleteAdorner);
                Assert.Empty(AdornersOf(cancel));
            }
            finally
            {
                if (dialog.IsVisible)
                {
                    dialog.Close(false);
                }
            }
        });
    }

    private static Button ButtonWithText(Window dialog, string text) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(button => button.Content is string content && content == text);

    private static void AssertFrameMatchesControl(Visual root, Control control, Control adorner)
    {
        control.UpdateLayout();
        var controlOrigin = control.TranslatePoint(default, root) ?? throw new InvalidOperationException("No control transform.");
        var adornerOrigin = adorner.TranslatePoint(default, root) ?? throw new InvalidOperationException("No adorner transform.");
        Assert.InRange(Math.Abs(controlOrigin.X - adornerOrigin.X), 0, 0.5);
        Assert.InRange(Math.Abs(controlOrigin.Y - adornerOrigin.Y), 0, 0.5);
        Assert.InRange(Math.Abs(control.Bounds.Width - adorner.Bounds.Width), 0, 0.5);
        Assert.InRange(Math.Abs(control.Bounds.Height - adorner.Bounds.Height), 0, 0.5);
    }

    private static IEnumerable<Control> AdornersOf(Control control) =>
        (AdornerLayer.GetAdornerLayer(control)?.Children ?? [])
            .Where(adorner => ReferenceEquals(AdornerLayer.GetAdornedElement(adorner), control));
}
