using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class LatestRequestTests
{
    [Fact]
    public async Task SlowOldAnswer_IsDropped()
    {
        var requests = new LatestRequest();
        var origin = new TaskCompletionSource<string>();
        var fork = new TaskCompletionSource<string>();
        var first = requests.RunAsync(() => origin.Task);
        var second = requests.RunAsync(() => fork.Task);

        fork.SetResult("fork branches");
        origin.SetResult("origin branches");

        Assert.Equal("fork branches", await second);
        Assert.Null(await first);
    }
}
