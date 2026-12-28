using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class SafeFileNameTests
{
    [Theory]
    [InlineData("src/dir/Report.TXT", "Report.TXT")]
    [InlineData("README.md", "README.md")]
    [InlineData(".gitignore", ".gitignore")]
    public void FromGitPath_KeepsTheBaseName(string path, string expected)
    {
        Assert.Equal(expected, SafeFileName.FromGitPath(path));
    }

    [Theory]
    [InlineData("CON", "_CON")]
    [InlineData("con.txt", "_con.txt")]
    [InlineData("NUL.log", "_NUL.log")]
    [InlineData("COM1", "_COM1")]
    [InlineData("lpt9.tar.gz", "_lpt9.tar.gz")]
    public void Sanitize_PrefixesWindowsReservedNames(string name, string expected)
    {
        Assert.Equal(expected, SafeFileName.Sanitize(name));
    }

    [Fact]
    public void Sanitize_ReplacesInvalidCharactersAndTrimsDotsAndSpaces()
    {
        var sanitized = SafeFileName.Sanitize("a<b>c:d\"e\\f|g?h*i. . ");

        Assert.DoesNotContain(sanitized, character => SafeFileName.IsInvalid(character));
        Assert.False(sanitized.EndsWith(' ') || sanitized.EndsWith('.'));
        Assert.Equal("a_b_c_d_e_f_g_h_i", sanitized);
    }

    [Fact]
    public void Sanitize_UsesFallbackForEmptyNames()
    {
        Assert.Equal("file", SafeFileName.Sanitize(null));
        Assert.Equal("file", SafeFileName.Sanitize(""));
        Assert.Equal("file", SafeFileName.Sanitize(" . . "));
    }

    [Fact]
    public void Sanitize_CapsLengthAndKeepsTheExtension()
    {
        var name = new string('a', 200) + ".txt";

        var sanitized = SafeFileName.Sanitize(name);

        Assert.True(sanitized.Length <= SafeFileName.MaxLength);
        Assert.EndsWith(".txt", sanitized, StringComparison.Ordinal);
    }

    [Fact]
    public void Sanitize_TruncatesAnOversizedExtension()
    {
        var name = "name." + new string('x', 200);

        var sanitized = SafeFileName.Sanitize(name);

        Assert.True(sanitized.Length <= SafeFileName.MaxLength);
        Assert.False(sanitized.EndsWith('.'));
    }

    [Fact]
    public void FromGitPath_SameBaseNameInDifferentFolders_IsTheSameSafeName()
    {
        Assert.Equal(SafeFileName.FromGitPath("a/readme.txt"), SafeFileName.FromGitPath("b/readme.txt"));
    }
}
