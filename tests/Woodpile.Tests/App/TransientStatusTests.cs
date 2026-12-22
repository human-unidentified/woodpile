using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class TransientStatusTests
{
    [Fact]
    public void EndOfBackgroundWork_GivesTheCommandResultBack()
    {
        var status = new TransientStatus();

        var shown = status.Apply("Stash kept", "Loading the file list...");
        shown = status.Apply(shown, "Building the file list: 50%");
        Assert.Equal("Building the file list: 50%", shown);

        Assert.Equal("Stash kept", status.Apply(shown, null));
    }

    [Fact]
    public void EndOfBackgroundWork_KeepsAMessageThatCameLater()
    {
        var status = new TransientStatus();

        status.Apply("Old", "Loading the file list...");

        Assert.Equal("New", status.Apply("New", null));
    }

    [Fact]
    public void EndOfBackgroundWork_WithNothingShown_KeepsTheMessage()
    {
        Assert.Equal("Result", new TransientStatus().Apply("Result", null));
    }
}
