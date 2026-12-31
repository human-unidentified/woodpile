using Avalonia.Input;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class RefreshStatusTabWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task RefreshThatEndsOnAnotherTab_ShowsNoMessageThere()
    {
        using var repo = HistoryRepo.Create(1);
        using var otherRepo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var other = await driver.OpenAsync(otherRepo, commits: 1);
            var tab = await driver.OpenAsync(repo, commits: 1);
            await driver.WaitForIdleAsync();
            var history = tab.HistoryItems;
            var read = new TaskCompletionSource();
            tab.Session.Runner.StartGate = read.Task;

            driver.Press(PhysicalKey.F5);
            driver.ViewModel.ActiveTab = other;
            read.SetResult();

            // The history loads again only after the refresh has set its message.
            await driver.WaitForAsync(() => !ReferenceEquals(history, tab.HistoryItems));
            Assert.Equal(string.Empty, driver.ViewModel.StatusMessage);
        });
    }
}
