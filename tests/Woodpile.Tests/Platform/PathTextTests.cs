using Woodpile.Platform.Text;

namespace Woodpile.Tests.Platform;

public sealed class PathTextTests
{
    [Fact]
    public void Same_IgnoresTrailingDirectorySeparators()
    {
        var path = Path.Combine(Path.GetTempPath(), "woodpile-example");

        Assert.True(PathText.Same(path, path + Path.DirectorySeparatorChar));
        Assert.True(PathText.Same(path + Path.DirectorySeparatorChar, path + Path.DirectorySeparatorChar + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void Same_NormalizesRelativeSegments()
    {
        var path = Path.Combine(Path.GetTempPath(), "woodpile-example");

        Assert.True(PathText.Same(path, Path.Combine(path, "..", "woodpile-example")));
    }

    [Fact]
    public void Same_DifferentPaths_ReturnsFalse()
    {
        var path = Path.Combine(Path.GetTempPath(), "woodpile-example");

        Assert.False(PathText.Same(path, Path.Combine(path, "child")));
    }

    [Fact]
    public void Same_RootWithTrailingSeparator_IsTheSameRoot()
    {
        var root = Path.GetPathRoot(Path.GetTempPath())!;

        Assert.True(PathText.Same(root, root + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void Same_MatchesCaseOnlyOnWindows()
    {
        var path = Path.Combine(Path.GetTempPath(), "woodpile-example");
        var otherCase = path.ToUpperInvariant();

        Assert.Equal(OperatingSystem.IsWindows(), PathText.Same(path, otherCase));
    }

    [Fact]
    public void Same_HandlesNullAsStringEqualityDoes()
    {
        Assert.True(PathText.Same(null, null));
        Assert.False(PathText.Same(null, "path"));
        Assert.False(PathText.Same("path", null));
    }
}
