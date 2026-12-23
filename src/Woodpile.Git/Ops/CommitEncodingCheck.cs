using System.Text;
using System.Text.Unicode;

namespace Woodpile.Git.Ops;

/// <summary>One text that git writes into a new commit.</summary>
/// <param name="Harmed">git as configured would damage the text.</param>
/// <param name="SafeAsUtf8">git with a UTF-8 override would keep the text.</param>
internal readonly record struct CommitText(bool Harmed, bool SafeAsUtf8, string Name);

/// <summary>Says what git does to a text when i18n.commitEncoding is <paramref name="commitEncoding"/>.</summary>
internal sealed class CommitEncodingCheck(string commitEncoding)
{
    private readonly Encoding? _own = Find(commitEncoding);

    /// <summary>Bytes that git copies without conversion, such as a prepared message or a branch name.</summary>
    public static CommitText AsIs(ReadOnlySpan<byte> text, string name)
    {
        if (Ascii.IsValid(text))
        {
            return new CommitText(false, true, name);
        }

        // Bytes that are not UTF-8 are taken to be in the configured encoding already.
        var isUtf8 = Utf8.IsValid(text);
        return new CommitText(isUtf8, isUtf8, name);
    }

    /// <summary>Text of a commit that git reads and converts to the configured encoding.</summary>
    /// <param name="encoding">The encoding header of the commit, or null.</param>
    public CommitText Converted(ReadOnlySpan<byte> text, string? encoding, string name)
    {
        if (Ascii.IsValid(text))
        {
            return new CommitText(false, true, name);
        }

        var source = Find(encoding ?? "UTF-8");
        var decoded = Decode(source, text);
        if (IsOwn(source))
        {
            return new CommitText(false, decoded is not null, name);
        }

        // git keeps bytes that it cannot read.
        return decoded is null ? new CommitText(false, false, name) : new CommitText(!Fits(decoded), true, name);
    }

    public bool IsOwnName(string encoding) => IsOwn(Find(encoding));

    private bool IsOwn(Encoding? other) => other is not null && other.CodePage == _own?.CodePage;

    private bool Fits(string text)
    {
        try
        {
            _own?.GetByteCount(text);
            return _own is not null;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }

    private static string? Decode(Encoding? encoding, ReadOnlySpan<byte> bytes)
    {
        try
        {
            return encoding?.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    // .NET does not know every name that git accepts, for example "cp1251".
    private static Encoding? Find(string name)
    {
        name = name.Trim();
        var digits = name.TrimStart('c', 'C', 'p', 'P', 'w', 'W', 'i', 'I', 'n', 'N', 'd', 'D', 'o', 'O', 's', 'S', '-');
        var isCodePage = (name.StartsWith("cp", StringComparison.OrdinalIgnoreCase) || name.StartsWith("win", StringComparison.OrdinalIgnoreCase))
            && int.TryParse(digits, out _);
        var encoder = EncoderFallback.ExceptionFallback;
        var decoder = DecoderFallback.ExceptionFallback;
        try
        {
            if (isCodePage)
            {
                var page = int.Parse(digits, System.Globalization.CultureInfo.InvariantCulture);
                return CodePagesEncodingProvider.Instance.GetEncoding(page, encoder, decoder)
                    ?? Encoding.GetEncoding(page, encoder, decoder);
            }

            return CodePagesEncodingProvider.Instance.GetEncoding(name, encoder, decoder)
                ?? Encoding.GetEncoding(name, encoder, decoder);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}
