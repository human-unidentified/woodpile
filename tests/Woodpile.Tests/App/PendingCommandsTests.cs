using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class PendingCommandsTests
{
    [Fact]
    public void NoCommand_IsIdle()
    {
        var commands = new PendingCommands();

        Assert.False(commands.IsBusy);
        Assert.True(commands.WhenIdleAsync().IsCompleted);
    }

    [Fact]
    public void TwoCommands_AreBusyUntilTheLastOneEnds()
    {
        var commands = new PendingCommands();
        var first = commands.Begin();
        var second = commands.Begin();
        var idle = commands.WhenIdleAsync();

        first.Dispose();
        first.Dispose();

        Assert.True(commands.IsBusy);
        Assert.False(idle.IsCompleted);

        second.Dispose();

        Assert.False(commands.IsBusy);
        Assert.True(idle.IsCompleted);
    }
}
