namespace Woodpile.Git.Ops;

internal static class BinarySniffer
{
    // Git treats a file as binary when it finds a NUL byte in the first 8000 bytes.
    private const int SniffLength = 8000;

    public static bool HasNul(ReadOnlySpan<char> text) => text[..Math.Min(text.Length, SniffLength)].Contains('\0');

    public static bool HasNul(ReadOnlySpan<byte> bytes) => bytes[..Math.Min(bytes.Length, SniffLength)].Contains((byte)0);
}
