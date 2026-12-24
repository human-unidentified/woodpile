using Woodpile.App.Views;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class UiDispatcherWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task BackgroundPostsRunLast_AndAThrowingTickKeepsTheTimerRunning()
    {
        await app.RunAsync(
            async driver =>
            {
                var ui = new AvaloniaUiDispatcher();
                var order = new List<string>();
                ui.PostInBackground(() => order.Add("background"));
                ui.Post(() => order.Add("normal"));
                await driver.WaitForAsync(() => order.Count == 2);
                Assert.Equal(["normal", "background"], order);

                var ticks = 0;
                var timer = ui.CreateTimer(TimeSpan.FromMilliseconds(10), () =>
                {
                    if (++ticks == 1)
                    {
                        throw new InvalidOperationException("The first tick fails.");
                    }
                });
                timer.Start();
                var dialog = await driver.WaitForDialogAsync<CrashDialog>();
                await driver.WaitForAsync(() => ticks >= 3, () => $"{ticks} ticks");
                Assert.True(timer.IsEnabled);
                timer.Stop();
                dialog.Close();
            },
            expectedUiError: "The first tick fails.");
    }
}
