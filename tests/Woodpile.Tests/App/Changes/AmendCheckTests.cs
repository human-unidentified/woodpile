using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class AmendCheckTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(null, null, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)]
    [InlineData(false, null, true)]
    [InlineData(null, true, true)]
    public void SameCommit_StopsOnlyForANewWarning(bool? shown, bool? now, bool stops) =>
        Assert.Equal(stops, AmendCheck.StopReason(new AmendCheck("a", shown), new AmendCheck("a", now)) is not null);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(null, true)]
    public void NoAnswerShownYet_StopsForAWarning(bool? now, bool stops) =>
        Assert.Equal(stops, AmendCheck.StopReason(null, new AmendCheck("a", now)) is not null);

    [Fact]
    public void OtherCommit_Stops() =>
        Assert.NotNull(AmendCheck.StopReason(new AmendCheck("a", false), new AmendCheck("b", false)));
}
