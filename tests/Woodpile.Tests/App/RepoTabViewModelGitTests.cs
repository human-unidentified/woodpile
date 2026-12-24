using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class RepoTabViewModelGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly InlineUiDispatcher _ui = new() { HoldPosts = true };

    public void Dispose() => _repo.Dispose();

    [Fact]
    public async Task SetAutoFetchMinutes_StartsAndStopsTheTimer()
    {
        using var tab = await TestTab.OpenAsync(_repo, _ui);
        var timer = Assert.Single(_ui.Timers, timer => timer.Interval == TimeSpan.Zero);

        tab.SetAutoFetchMinutes(5);
        Assert.True(timer.IsEnabled);
        Assert.Equal(TimeSpan.FromMinutes(5), timer.Interval);

        tab.SetAutoFetchMinutes(0);
        Assert.False(timer.IsEnabled);
    }
}
