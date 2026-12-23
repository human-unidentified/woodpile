namespace Woodpile.Git.Ops;

/// <summary>The bytes of a commit object, without any conversion.</summary>
internal sealed record StoredCommit(string Name, ReadOnlyMemory<byte> Bytes)
{
    public string? Encoding
    {
        get
        {
            var header = Header("encoding "u8);
            return header.IsEmpty ? null : System.Text.Encoding.ASCII.GetString(header);
        }
    }

    public ReadOnlySpan<byte> Author()
    {
        var author = Header("author "u8);
        var email = author.LastIndexOf(" <"u8);
        return email < 0 ? author : author[..email];
    }

    public ReadOnlySpan<byte> Message()
    {
        var end = Bytes.Span.IndexOf("\n\n"u8);
        return end < 0 ? [] : Bytes.Span[(end + 2)..];
    }

    public ReadOnlySpan<byte> Subject()
    {
        var message = Message();
        var end = message.IndexOf("\n\n"u8);
        return end < 0 ? message : message[..end];
    }

    /// <summary>The author name and the message. git converts them together.</summary>
    public ReadOnlySpan<byte> Text() => (byte[])[.. Author(), (byte)'\n', .. Message()];

    private ReadOnlySpan<byte> Header(ReadOnlySpan<byte> key)
    {
        var rest = Bytes.Span;
        while (true)
        {
            var end = rest.IndexOf((byte)'\n');
            if (end <= 0)
            {
                return [];
            }

            if (rest[..end].StartsWith(key))
            {
                return rest[key.Length..end];
            }

            rest = rest[(end + 1)..];
        }
    }
}
