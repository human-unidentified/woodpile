using System.Globalization;
using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class HistoryReloadRuleTests
{
    [Fact]
    public void NothingToKeep_ShowsTheFirstRows() =>
        Assert.True(CanShow(count: 1, reveal: null, selected: null, firstVisible: null));

    [Theory]
    [InlineData("c10", 500, true)]
    [InlineData("c50", 20, false)]
    [InlineData("c900", 500, true)]
    public void AtTheTop_WaitsOnlyForASelectedCommitThatIsVisible(string selected, int count, bool expected) =>
        Assert.Equal(expected, CanShow(count, null, selected, null));

    [Theory]
    [InlineData("c300", 500, true)]
    [InlineData("c450", 500, false)]
    [InlineData("c25000", 24000, false)]
    [InlineData("c25000", 25500, true)]
    public void Scrolled_WaitsForAScreenBelowTheFirstVisibleCommit(string firstVisible, int count, bool expected) =>
        Assert.Equal(expected, CanShow(count, null, "c10", firstVisible));

    [Theory]
    [InlineData("gone10", 5000, false)]
    [InlineData("gone10", 5500, true)]
    [InlineData("gone20000", 30000, false)]
    [InlineData("gone20000", 45500, true)]
    public void CommitThatIsGone_DoesNotHoldTheOldRows(string sha, int count, bool expected)
    {
        Assert.Equal(expected, CanShow(count, null, sha, sha));
    }

    [Theory]
    [InlineData("c300", 500, true)]
    [InlineData("gone300", 200000, false)]
    public void CommitToReveal_HasNoLimit(string reveal, int count, bool expected) =>
        Assert.Equal(expected, CanShow(count, reveal, "c10", "c10"));

    private static bool CanShow(int count, string? reveal, string? selected, string? firstVisible) =>
        HistoryReloadRule.CanShow(
            sha => sha.StartsWith('c') && OldIndex(sha) < count ? OldIndex(sha) : -1,
            count,
            OldIndex,
            reveal,
            selected,
            firstVisible);

    private static int OldIndex(string sha) => int.Parse(sha.TrimStart('c', 'g', 'o', 'n', 'e'), CultureInfo.InvariantCulture);
}
