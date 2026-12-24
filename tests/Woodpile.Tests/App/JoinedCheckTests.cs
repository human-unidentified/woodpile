using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class JoinedCheckTests
{
    private readonly JoinedCheck _check = new();
    private readonly List<TaskCompletionSource<bool>> _runs = [];
    private int _failures;

    [Fact]
    public async Task RequestsDuringARun_TogetherAskForOneMoreRun()
    {
        var first = Request();
        for (var i = 0; i < 4; i++)
        {
            await Request();
        }

        _runs[0].SetResult(true);
        _runs[1].SetResult(true);
        await first;

        Assert.Equal(2, _runs.Count);
        Assert.Equal(0, _failures);
    }

    [Fact]
    public async Task FailedCheck_EndsTheRun_AndReportsOnce()
    {
        var first = Request();
        await Request();

        _runs[0].SetResult(false);
        await first;

        Assert.Single(_runs);
        Assert.Equal(1, _failures);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancel_DropsTheRun_AndTheNextRequestStartsAgain(bool held)
    {
        var first = Request();
        await Request();

        _check.Cancel();
        var next = Request();
        _runs[0].SetResult(held);
        await first;

        Assert.Equal(2, _runs.Count);
        Assert.Equal(0, _failures);
        _runs[1].SetResult(true);
        await next;
    }

    private Task Request() => _check.RequestAsync(
        _ =>
        {
            _runs.Add(new TaskCompletionSource<bool>());
            return _runs[^1].Task;
        },
        () =>
        {
            _failures++;
            return Task.CompletedTask;
        });
}
