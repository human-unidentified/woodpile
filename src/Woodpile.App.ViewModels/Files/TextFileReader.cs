using System.Text;
using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

internal enum TextFileKind
{
    Text,
    Missing,
    TooLarge,
    Binary,
}

/// <param name="Size">The bytes on disk. Zero for a missing file.</param>
/// <param name="ContentId">Changes with the content. Null for a missing file.</param>
/// <param name="Text">The text with "\n" line ends. Empty when the file is not read as text.</param>
internal sealed record TextFileContent(TextFileKind Kind, long Size = 0, string? ContentId = null, string Text = "")
{
    public List<DiffLine> ToDiffLines(DiffLineKind kind)
    {
        var lines = Text.Split('\n');
        var count = lines[^1].Length == 0 ? lines.Length - 1 : lines.Length;
        var result = new List<DiffLine>(count);
        for (var i = 0; i < count; i++)
        {
            result.Add(new DiffLine(kind, null, kind == DiffLineKind.Added ? i + 1 : null, lines[i]));
        }

        return result;
    }
}

/// <summary>Reads a working file that the Changes pane shows without a git diff.</summary>
internal static class TextFileReader
{
    private const int MaxBytes = 1024 * 1024;

    public static async Task<TextFileContent> ReadAsync(string fullPath, CancellationToken cancellationToken)
    {
        if (!File.Exists(fullPath))
        {
            return new TextFileContent(TextFileKind.Missing);
        }

        var info = new FileInfo(fullPath);
        if (info.Length > MaxBytes)
        {
            return new TextFileContent(TextFileKind.TooLarge, info.Length, ShownChanges.SizeStamp(info));
        }

        return Decode(await File.ReadAllBytesAsync(fullPath, cancellationToken));
    }

    /// <summary>The same rules without a task, for a caller that is off the UI thread already.</summary>
    public static TextFileContent Read(string fullPath)
    {
        if (!File.Exists(fullPath))
        {
            return new TextFileContent(TextFileKind.Missing);
        }

        var info = new FileInfo(fullPath);
        return info.Length > MaxBytes
            ? new TextFileContent(TextFileKind.TooLarge, info.Length, ShownChanges.SizeStamp(info))
            : Decode(File.ReadAllBytes(fullPath));
    }

    private static TextFileContent Decode(byte[] bytes)
    {
        var contentId = ShownChanges.ContentHash(bytes);
        return bytes.AsSpan().IndexOf((byte)0) >= 0
            ? new TextFileContent(TextFileKind.Binary, bytes.Length, contentId)
            : new TextFileContent(
                TextFileKind.Text,
                bytes.Length,
                contentId,
                Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n", StringComparison.Ordinal));
    }
}
