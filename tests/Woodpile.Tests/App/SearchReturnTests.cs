using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class SearchReturnTests
{
    [Theory]
    [InlineData(null, "c5", "c5", false)]
    [InlineData(null, null, null, false)]
    [InlineData("c70", "c5", "c70", true)]
    [InlineData("c70", null, "c70", true)]
    [InlineData("gone", "c5", "c5", false)]
    [InlineData(null, "gone", null, false)]
    public void TheListGoesBack_UnlessACommitWasChosenInTheSearch(
        string? chosen,
        string? before,
        string? expectedSha,
        bool expectedReveal) =>
        Assert.Equal((expectedSha, expectedReveal), SearchReturn.Resolve(chosen, before, sha => sha == "gone" ? -1 : 1));
}
