using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class DialogCommandGateTests
{
    private readonly DialogCommandGate _gate;
    private bool _busyShown;
    private int _started;

    public DialogCommandGateTests() => _gate = new DialogCommandGate(busy => _busyShown = busy);

    [Fact]
    public async Task SecondCommand_DuringTheFirst_DoesNotStart()
    {
        var first = new TaskCompletionSource();
        var running = RunAsync(first.Task);

        await RunAsync(Task.CompletedTask);
        Assert.Equal(1, _started);

        first.SetResult();
        await running;
        await RunAsync(Task.CompletedTask);
        Assert.Equal(2, _started);
    }

    [Fact]
    public async Task FailedCommand_LetsTheNextOneStart()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(Task.FromException(new InvalidOperationException())));

        await RunAsync(Task.CompletedTask);

        Assert.Equal(2, _started);
    }

    [Fact]
    public async Task EndOfAReleasedCommand_KeepsTheGateOfTheNextOne()
    {
        var first = new TaskCompletionSource();
        var second = new TaskCompletionSource();
        var running = RunAsync(first.Task);
        _gate.Release();
        var next = RunAsync(second.Task);

        first.SetResult();
        await running;
        await RunAsync(Task.CompletedTask);

        Assert.Equal(2, _started);
        second.SetResult();
        await next;
    }

    [Theory]
    [InlineData("end")]
    [InlineData("dialog")]
    [InlineData("release")]
    public async Task RefusedCommand_ShowsTheBusySignUntilTheReadEnds(string readEnds)
    {
        var first = new TaskCompletionSource();
        var running = RunAsync(first.Task);
        Assert.False(_busyShown);

        await RunAsync(Task.CompletedTask);
        Assert.True(_busyShown);

        if (readEnds == "dialog")
        {
            _gate.DialogOpens();
        }
        else if (readEnds == "release")
        {
            _gate.Release();
        }
        else
        {
            first.SetResult();
            await running;
        }

        Assert.False(_busyShown);
        first.TrySetResult();
        await running;
    }

    [Fact]
    public async Task ReleaseOwn_OutsideTheCommand_KeepsTheGate()
    {
        var first = new TaskCompletionSource();
        var running = RunAsync(first.Task);

        _gate.ReleaseOwn();
        await RunAsync(Task.CompletedTask);

        Assert.Equal(1, _started);
        first.SetResult();
        await running;
        await RunAsync(Task.CompletedTask);
        Assert.Equal(2, _started);
    }

    [Fact]
    public async Task ReleaseOwn_AfterAnotherCommandTookTheGate_KeepsItsGate()
    {
        var read = new TaskCompletionSource();
        var second = new TaskCompletionSource();
        var running = _gate.RunAsync(async () =>
        {
            _gate.ReleaseOwn();
            await read.Task;
            _gate.ReleaseOwn();
        });
        var next = RunAsync(second.Task);

        read.SetResult();
        await running;
        await RunAsync(Task.CompletedTask);

        Assert.Equal(1, _started);
        second.SetResult();
        await next;
    }

    private Task RunAsync(Task work) => _gate.RunAsync(() =>
    {
        _started++;
        return work;
    });
}
