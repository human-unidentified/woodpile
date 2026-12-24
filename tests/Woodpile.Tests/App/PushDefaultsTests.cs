using Woodpile.App.ViewModels.Flows;

namespace Woodpile.Tests.App;

public sealed class PushDefaultsTests
{
    [Fact]
    public void UpstreamOnAnotherRemote_GivesItsBranchName_AndKeepsTheChosenRemote()
    {
        var defaults = PushDefaults.Resolve(["origin", "fork"], "origin", null, "topic", "topic", "fork/their-topic");

        Assert.Equal(new PushDefaults("origin", "their-topic"), defaults);
    }

    [Fact]
    public void NoUpstream_GivesTheLocalName_AndTheResolvedRemote()
    {
        var defaults = PushDefaults.Resolve(["origin", "fork"], null, "fork", "topic", "topic", string.Empty);

        Assert.Equal(new PushDefaults("fork", "topic"), defaults);
    }

    [Fact]
    public void NoResolvedRemote_GivesTheFirstRemote()
    {
        var defaults = PushDefaults.Resolve(["fork", "origin"], null, null, "topic", "topic", string.Empty);

        Assert.Equal(new PushDefaults("fork", "topic"), defaults);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void NoChosenRemote_GivesTheResolvedRemote(string? selectedRemote)
    {
        var defaults = PushDefaults.Resolve(["origin", "fork"], selectedRemote, "fork", "topic", "topic", "fork/topic");

        Assert.Equal("fork", defaults.Remote);
    }

    [Fact]
    public void RemoteChosenInTheMenu_WinsOverTheResolvedRemote()
    {
        var defaults = PushDefaults.Resolve(["origin", "fork"], "fork", "origin", "topic", "topic", "origin/topic");

        Assert.Equal("fork", defaults.Remote);
    }

    [Fact]
    public void UnknownChosenRemote_GivesTheFirstRemote()
    {
        var defaults = PushDefaults.Resolve(["origin", "fork"], "gone", "fork", "topic", "topic", string.Empty);

        Assert.Equal("origin", defaults.Remote);
    }

    [Fact]
    public void RemoteNameWithASlash_IsCutFromTheUpstreamAsAWhole()
    {
        var defaults = PushDefaults.Resolve(["origin", "team/fork"], null, "team/fork", "topic", "topic", "team/fork/feature/x");

        Assert.Equal(new PushDefaults("team/fork", "feature/x"), defaults);
    }

    [Fact]
    public void AnotherBranchThanTheCurrentOne_DoesNotUseTheUpstreamOfTheCurrentBranch()
    {
        var defaults = PushDefaults.Resolve(["origin"], null, "origin", "other", "main", "origin/main");

        Assert.Equal("other", defaults.RemoteBranch);
    }
}
