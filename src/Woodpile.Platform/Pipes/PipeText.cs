using System.Buffers.Binary;
using System.Text;

namespace Woodpile.Platform.Pipes;

/// <summary>One text on a pipe: the byte count, then UTF-8. The count -1 means null.</summary>
internal static class PipeText
{
    private const int MaxBytes = 64 * 1024;

    public static async Task WriteAsync(Stream pipe, string? text, CancellationToken cancellationToken)
    {
        var bytes = text is null ? [] : Encoding.UTF8.GetBytes(text);
        var frame = new byte[sizeof(int) + bytes.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, text is null ? -1 : bytes.Length);
        bytes.CopyTo(frame, sizeof(int));
        await pipe.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
        await pipe.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public static async Task<string?> ReadAsync(Stream pipe, CancellationToken cancellationToken)
    {
        var header = new byte[sizeof(int)];
        await pipe.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length == -1)
        {
            return null;
        }

        if (length is < 0 or > MaxBytes)
        {
            throw new IOException("The pipe message has a wrong length.");
        }

        var bytes = new byte[length];
        await pipe.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
        return Encoding.UTF8.GetString(bytes);
    }
}
