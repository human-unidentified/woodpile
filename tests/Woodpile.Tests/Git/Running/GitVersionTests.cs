using Woodpile.Git.Running;

namespace Woodpile.Tests.Git.Running;

public sealed class GitVersionTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("unknown", false)]
    [InlineData("2.53.9", false)]
    [InlineData("2.54.0", true)]
    [InlineData("2.56.1.windows.2", true)]
    public void LastModifiedRequiresKnownGit254(string? text, bool expected)
    {
        GitVersion? version = GitVersion.TryParse(text, out var parsed) ? parsed : null;
        Assert.Equal(expected, GitVersionRequirement.SupportsLastModified(version));
    }

    [Fact]
    public void Parse_ComparesMinorNumbersNumerically()
    {
        var older = GitVersion.Parse("2.9.0");
        var newer = GitVersion.Parse("2.30.0");

        Assert.True(older < newer);
        Assert.True(newer > older);
        Assert.NotEqual(older, newer);
    }

    [Fact]
    public void Parse_IgnoresVendorSuffix()
    {
        var version = GitVersion.Parse("2.56.1.windows.2");

        Assert.Equal(new GitVersion(2, 56, 1), version);
        Assert.True(version > GitVersion.Parse("2.56.0"));
        Assert.True(GitVersion.Parse("2.32.0.windows.1") >= GitVersionRequirement.MinimumVersion);
    }

    [Fact]
    public void Parse_AcceptsTwoPartVersion()
    {
        Assert.Equal(new GitVersion(2, 32, 0), GitVersion.Parse("2.32"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("unknown")]
    [InlineData("v2.32.0")]
    [InlineData("2.")]
    public void TryParse_RejectsInvalidText(string text)
    {
        Assert.False(GitVersion.TryParse(text, out _));
    }

    [Fact]
    public void IsSupported_DecidesForVersion()
    {
        Assert.False(GitVersionRequirement.IsSupported(new GitVersion(2, 25, 0)));
        Assert.False(GitVersionRequirement.IsSupported(new GitVersion(2, 31, 9)));
        Assert.True(GitVersionRequirement.IsSupported(new GitVersion(2, 32, 0)));
        Assert.True(GitVersionRequirement.IsSupported(new GitVersion(2, 56, 1)));
    }

    [Theory]
    [InlineData("2.25.1", false)]
    [InlineData("2.31.1.windows.1", false)]
    [InlineData("2.32.0", true)]
    [InlineData("2.32.0.windows.2", true)]
    [InlineData("2.56.1.windows.2", true)]
    [InlineData("not a version", false)]
    public void IsSupported_DecidesForVersionText(string text, bool expected)
    {
        Assert.Equal(expected, GitVersionRequirement.IsSupported(text));
    }

    [Fact]
    public void TooOldMessages_NameFoundAndRequiredVersions()
    {
        Assert.Equal(
            "Woodpile found Git 2.25.1 at /usr/bin/git. Woodpile needs Git 2.32 or later. Update Git, then start Woodpile again.",
            GitVersionRequirement.TooOldMessage("2.25.1", "/usr/bin/git"));
        Assert.Equal(
            "Git 2.25.1 is too old. Woodpile needs 2.32 or later.",
            GitVersionRequirement.TooOldSettingsMessage("2.25.1"));
    }
}
