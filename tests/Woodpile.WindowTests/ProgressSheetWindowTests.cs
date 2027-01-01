using Avalonia.Controls;
using Woodpile.App.ViewModels;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ProgressSheetWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task CloseAfterAnError_GivesTheFocusBack()
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var filter = driver.Find<TextBox>("SidebarFilterBox");
            filter.Focus();
            await driver.WaitForAsync(() => filter.IsFocused);
            var gate = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var run = driver.ViewModel.Operations.RunAsync(tab, ProgressTitle.Pull, (_, _) => gate.Task);
            var cancel = driver.Find<Button>("ProgressCancelButton");
            await driver.WaitForAsync(() => cancel.IsFocused);

            gate.SetResult("The remote refused the request.");
            await run;
            var close = driver.Find<Button>("ProgressCloseButton");
            await driver.WaitForAsync(() => close is { IsEffectivelyVisible: true, Bounds.Width: > 0 });
            WindowDriver.Click(close);

            await driver.WaitForAsync(() => filter.IsFocused);
            Assert.False(tab.Progress.IsVisible);
        });
    }
}
