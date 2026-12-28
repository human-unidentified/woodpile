using Woodpile.Platform.Text;

namespace Woodpile.Tests.Platform;

public sealed class ShaTextTests
{
    [Theory]
    [InlineData("0123456789abcdef0123456789abcdef01234567", "0123456")]
    [InlineData("0123456", "0123456")]
    [InlineData("012", "012")]
    [InlineData("", "")]
    public void ShortSha_UsesSevenCharacters(string sha, string expected)
    {
        Assert.Equal(expected, ShaText.ShortSha(sha));
    }
}
