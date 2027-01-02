using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class BrowserReferenceTests
{
    [Fact]
    public void NamedRefs_PreserveKindAndCase()
    {
        Assert.NotEqual(BrowserReference.Named("refs/heads/main"), BrowserReference.Named("refs/tags/main"));
        Assert.NotEqual(BrowserReference.Named("refs/heads/Feature"), BrowserReference.Named("refs/heads/feature"));
        Assert.Throws<ArgumentException>(() => BrowserReference.Named("main"));
    }

    [Theory]
    [InlineData(40)]
    [InlineData(64)]
    public void Snapshot_AcceptsFullShaAndNormalizesCase(int length)
    {
        var reference = BrowserReference.Snapshot(new string('A', length));

        Assert.True(reference.IsSnapshot);
        Assert.Equal(new string('a', length), reference.Value);
        Assert.Equal(reference, BrowserReference.Snapshot(new string('a', length)));
    }

    [Fact]
    public void InitialReference_KeepsHexLengthsUnresolvedUntilTheRepositoryIsKnown()
    {
        var named = BrowserReference.FromInitialReference("refs/heads/main");
        Assert.False(named.IsSnapshot);
        Assert.Equal("refs/heads/main", named.Value);
        Assert.Equal("refs/heads/main", BrowserReference.FromInitialReference("main").Value);
        var forty = new string('a', 40);
        var fortyReference = BrowserReference.FromInitialReference(forty);
        Assert.False(fortyReference.IsSnapshot);
        Assert.Equal(forty, fortyReference.HexPrefix);
        var sixtyFour = new string('b', 64);
        var sixtyFourReference = BrowserReference.FromInitialReference(sixtyFour);
        Assert.False(sixtyFourReference.IsSnapshot);
        Assert.Equal(sixtyFour, sixtyFourReference.HexPrefix);
    }

    [Fact]
    public void Snapshot_RejectsShortOrInvalidObjectIds()
    {
        Assert.Throws<ArgumentException>(() => BrowserReference.Snapshot("abcdef1"));
        Assert.Throws<ArgumentException>(() => BrowserReference.Snapshot(new string('z', 40)));
    }
}
