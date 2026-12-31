namespace Woodpile.Git.Running;

internal sealed class PatchReadStream : Stream
{
    private readonly PatchReadBudget _budget;
    private readonly MemoryStream _buffer = new();
    private int _lineBytes;
    private int _fileStart;

    public PatchReadStream(PatchReadBudget budget)
    {
        ArgumentNullException.ThrowIfNull(budget);
        _budget = budget;
    }

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <summary>True: the last file of <see cref="ToArray"/> is over the limit and has only its header.</summary>
    internal bool IsFileTooLarge { get; private set; }

    internal byte[] ToArray() => _buffer.ToArray();

    public override void Flush()
    {
    }

    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        WriteCore(buffer.AsSpan(offset, count), CancellationToken.None);
    }

    public override void Write(ReadOnlySpan<byte> buffer) => WriteCore(buffer, CancellationToken.None);

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        return WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        try
        {
            WriteCore(buffer.Span, cancellationToken);
            return ValueTask.CompletedTask;
        }
        catch (Exception exception)
        {
            return ValueTask.FromException(exception);
        }
    }

    private void WriteCore(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        ThrowIfUnavailable(cancellationToken);
        if (data.IsEmpty)
        {
            return;
        }

        var lineBytes = _lineBytes;
        var lineLimit = _budget.MaxLineBytes;
        var violation = -1;
        for (var i = 0; i < data.Length; i++)
        {
            if (data[i] == (byte)'\n')
            {
                lineBytes = 0;
                continue;
            }

            if (lineBytes == lineLimit)
            {
                violation = i;
                break;
            }

            lineBytes++;
        }

        var lineAllowed = violation >= 0 ? violation : data.Length;
        if (lineAllowed == 0)
        {
            ThrowIfStopped(cancellationToken);
            _budget.MarkExhausted();
            throw new PatchReadLimitException();
        }

        var reserved = _budget.ReserveOutput(lineAllowed);
        var accepted = Math.Min(lineAllowed, reserved);
        if (accepted > 0)
        {
            ThrowIfStopped(cancellationToken);
            _buffer.Write(data[..accepted]);
            UpdateLineBytes(data[..accepted]);
            StopAtLargeFile(accepted);
        }

        if (accepted < data.Length)
        {
            ThrowIfStopped(cancellationToken);
            _budget.MarkExhausted();
            throw new PatchReadLimitException();
        }
    }

    private void StopAtLargeFile(int written)
    {
        if (_budget.MaxFileBytes is not { } maxBytes)
        {
            return;
        }

        // A line of the content starts with " ", "+", "-" or "\", so only a header line starts with "diff ".
        var next = "\ndiff "u8;
        var bytes = _buffer.GetBuffer().AsSpan(0, (int)_buffer.Length);
        var from = Math.Max(bytes.Length - written - next.Length + 1, _fileStart);
        var end = -1;
        while (end < 0 && bytes[from..].IndexOf(next) is var found and >= 0)
        {
            var start = from + found + 1;
            if (start - _fileStart > maxBytes)
            {
                end = start;
            }
            else
            {
                _fileStart = from = start;
            }
        }

        if (end < 0)
        {
            // The first bytes of the next header can be here already. They are not a part of this file.
            var tail = bytes[(bytes.LastIndexOf((byte)'\n') + 1)..];
            end = next[1..].StartsWith(tail) ? bytes.Length - tail.Length : bytes.Length;
        }

        if (end - _fileStart <= maxBytes)
        {
            return;
        }

        var hunk = bytes[_fileStart..].IndexOf("\n@@"u8);
        if (hunk >= 0)
        {
            _buffer.SetLength(_fileStart + hunk + 1);
        }

        IsFileTooLarge = true;
        throw new PatchReadLimitException();
    }

    private void ThrowIfUnavailable(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_budget.IsTimedOut)
        {
            throw new PatchReadTimedOutException();
        }

        if (_budget.IsExhausted)
        {
            throw new PatchReadLimitException();
        }
    }

    private void ThrowIfStopped(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_budget.IsTimedOut)
        {
            throw new PatchReadTimedOutException();
        }
    }

    private void UpdateLineBytes(ReadOnlySpan<byte> written)
    {
        var lastNewline = written.LastIndexOf((byte)'\n');
        _lineBytes = lastNewline >= 0 ? written.Length - lastNewline - 1 : _lineBytes + written.Length;
    }
}
