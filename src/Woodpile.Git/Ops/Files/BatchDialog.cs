using System.Globalization;
using System.Text;

namespace Woodpile.Git.Ops;

/// <summary>One question and one answer at a time, with a running "git cat-file --batch..." process.</summary>
internal sealed class BatchDialog(Stream input, Stream output)
{
    private readonly byte[] _buffer = new byte[4096];
    private int _start;
    private int _end;

    /// <summary>Writes a line of the input and reads the line that answers it.</summary>
    public async Task<BatchAnswer> AskAsync(string question, CancellationToken cancellationToken)
    {
        await input.WriteAsync(Encoding.UTF8.GetBytes(question + "\n"), cancellationToken).ConfigureAwait(false);
        await input.FlushAsync(cancellationToken).ConfigureAwait(false);

        // "<id> <kind> <size>" or "<id> missing".
        var parts = (await ReadLineAsync(cancellationToken).ConfigureAwait(false)).Split(' ');
        return parts is [_, var kind, var length]
            && long.TryParse(length, NumberStyles.None, CultureInfo.InvariantCulture, out var size)
            ? new BatchAnswer(kind == "blob", size)
            : default;
    }

    /// <summary>The bytes that follow an answer about a content, and the line end after them.</summary>
    public async Task<byte[]> ReadContentAsync(long size, CancellationToken cancellationToken)
    {
        var content = new byte[size];
        var buffered = (int)Math.Min(size, _end - _start);
        _buffer.AsSpan(_start, buffered).CopyTo(content);
        _start += buffered;
        await output.ReadExactlyAsync(content.AsMemory(buffered), cancellationToken).ConfigureAwait(false);
        await ReadLineAsync(cancellationToken).ConfigureAwait(false);
        return content;
    }

    private async Task<string> ReadLineAsync(CancellationToken cancellationToken)
    {
        var line = new StringBuilder();
        while (true)
        {
            if (_start == _end)
            {
                _start = 0;
                _end = await output.ReadAsync(_buffer, cancellationToken).ConfigureAwait(false);
                if (_end == 0)
                {
                    throw new EndOfStreamException("git cat-file gave no answer.");
                }
            }

            var next = (char)_buffer[_start++];
            if (next == '\n')
            {
                return line.ToString();
            }

            line.Append(next);
        }
    }

    internal readonly record struct BatchAnswer(bool IsBlob, long Size);
}
