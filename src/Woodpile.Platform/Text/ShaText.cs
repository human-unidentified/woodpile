namespace Woodpile.Platform.Text;

public static class ShaText
{
    public const int ShortLength = 7;

    public static string ShortSha(string sha) =>
        sha.Length > ShortLength ? sha[..ShortLength] : sha;
}
