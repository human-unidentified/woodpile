using Woodpile.App;
using Woodpile.Git.Running;

namespace Woodpile.Tests.App;

public sealed class AppRestartTests
{
    [Theory]
    [InlineData(StartMode.Restarted)]
    [InlineData(StartMode.WithoutTabs)]
    public void CreateStartInfo_NewProcessReadsTheSameMode(StartMode mode)
    {
        var start = AppRestart.CreateStartInfo("Woodpile", mode);

        Assert.Equal(mode, AppRestart.ReadMode(start.ArgumentList));
    }

    [Fact]
    public void ReadMode_NoOrOtherArguments_IsNormal()
    {
        Assert.Equal(StartMode.Normal, AppRestart.ReadMode([]));
        Assert.Equal(StartMode.Normal, AppRestart.ReadMode(["--other"]));
    }

    [Fact]
    public void CreateStartInfo_DoesNotStartTheAskPassHelper()
    {
        var start = AppRestart.CreateStartInfo("Woodpile", StartMode.Restarted);

        Assert.False(AskPassHelper.IsRequested([.. start.ArgumentList], start.Environment.TryGetValue(AskPass.ModeVariable, out var mode) ? mode : null));
    }
}
