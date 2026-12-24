using Woodpile.App.ViewModels;
using Woodpile.Tests.App.Fakes;

namespace Woodpile.Tests.App;

public sealed class TabProgressTests
{
    private readonly InlineUiDispatcher _ui = new();

    [Fact]
    public void Begin_Append_Complete_ShowTheRunAndItsError()
    {
        var progress = new TabProgress(_ui);
        var timer = Assert.Single(_ui.Timers);

        progress.Begin("Pushing", "main to origin", ProgressKind.Local);
        Assert.True(progress.IsRunning);
        Assert.True(progress.IsVisible);
        Assert.Equal("Pushing", progress.Title);
        Assert.True(timer.IsEnabled);

        progress.Append("10%\r90%\n");
        timer.Tick();
        Assert.Equal("90%\n", progress.Log);

        progress.Complete("rejected");
        Assert.False(progress.IsRunning);
        Assert.False(timer.IsEnabled);
        Assert.True(progress.HasError);
        Assert.True(progress.ShowOutput);
        Assert.Equal("90%\n\nrejected\n", progress.Log);
        Assert.True(progress.WhenIdleAsync().IsCompletedSuccessfully);
    }

    [Fact]
    public void Append_OffTheUiThread_OnlyPosts()
    {
        var progress = new TabProgress(_ui);
        var timer = Assert.Single(_ui.Timers);
        progress.Begin("Pushing", "main to origin");

        _ui.HasAccess = false;
        progress.Append("output");
        timer.Tick();
        Assert.Equal(1, _ui.PostedCount);
        Assert.Empty(progress.Log);

        _ui.HasAccess = true;
        _ui.RunPosted();
        timer.Tick();
        Assert.Equal("output", progress.Log);
    }
}
