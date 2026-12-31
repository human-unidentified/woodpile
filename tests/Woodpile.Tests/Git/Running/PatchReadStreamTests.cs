using System.Text;
using Woodpile.Git.Running;

namespace Woodpile.Tests.Git.Running;

public sealed class PatchReadStreamTests
{
    [Theory]
    [InlineData(0, 10)]
    [InlineData(-1, 10)]
    [InlineData(10, 0)]
    [InlineData(10, -1)]
    public void Budget_InvalidLimits_Throw(long maxOutputBytes, int maxLineBytes)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new PatchReadBudget(maxOutputBytes, maxLineBytes));
    }

    [Fact]
    public void Budget_InvalidTimeout_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PatchReadBudget(timeout: TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PatchReadBudget(timeout: TimeSpan.FromMilliseconds(-1)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(1000)]
    public void MaxFileBytes_KeepsWholeFilesAndTheHeaderOfTheLargeOne_AtAnyChunkSize(int chunk)
    {
        const string first = "diff --git a/a b/a\n@@ -0,0 +1 @@\n+a\n";
        const string header = "diff --git a/b b/b\n--- a/b\n+++ b/b\n";
        var patch = System.Text.Encoding.UTF8.GetBytes(first + header + "@@ -0,0 +1 @@\n+" + new string('b', 100) + "\n" + first);
        using var budget = new PatchReadBudget(maxFileBytes: 64);
        using var stream = new PatchReadStream(budget);

        Assert.Throws<PatchReadLimitException>(() =>
        {
            foreach (var part in patch.Chunk(chunk))
            {
                stream.Write(part, 0, part.Length);
            }
        });

        Assert.True(stream.IsFileTooLarge);
        Assert.Equal(first + header, System.Text.Encoding.UTF8.GetString(stream.ToArray()));
    }

    [Fact]
    public void MaxFileBytes_AFileOfExactlyTheLimit_IsNotCutByTheStartOfTheNextHeader()
    {
        var file = System.Text.Encoding.UTF8.GetBytes("diff --git a/a b/a\n@@ -0,0 +1 @@\n+a\n");
        using var budget = new PatchReadBudget(maxFileBytes: file.Length);
        using var stream = new PatchReadStream(budget);

        stream.Write(file, 0, file.Length);
        stream.Write(file, 0, 3);
        stream.Write(file, 3, file.Length - 3);

        Assert.False(stream.IsFileTooLarge);
        Assert.Equal(2 * file.Length, stream.ToArray().Length);
    }

    [Fact]
    public void Budget_DisposeTwice_IsSafe()
    {
        var budget = new PatchReadBudget();

        budget.Dispose();
        budget.Dispose();
    }

    [Fact]
    public async Task MaxOutputBytes_Exact_IsAccepted()
    {
        using var budget = new PatchReadBudget(maxOutputBytes: 4, maxLineBytes: 100);
        var stream = new PatchReadStream(budget);

        await WriteAsync(stream, Bytes("abcd"));

        Assert.Equal("abcd", Text(stream.ToArray()));
        Assert.Equal(4, budget.UsedOutputBytes);
        Assert.False(budget.IsExhausted);
    }

    [Fact]
    public async Task MaxOutputBytes_ExtraByte_ThrowsAndDoesNotStoreIt()
    {
        using var budget = new PatchReadBudget(maxOutputBytes: 4, maxLineBytes: 100);
        var stream = new PatchReadStream(budget);

        await WriteAsync(stream, Bytes("abcd"));
        await Assert.ThrowsAsync<PatchReadLimitException>(() => WriteAsync(stream, Bytes("e")));

        Assert.Equal("abcd", Text(stream.ToArray()));
        Assert.Equal(4, budget.UsedOutputBytes);
        Assert.True(budget.IsExhausted);
        Assert.False(budget.IsTimedOut);
    }

    [Fact]
    public async Task MaxOutputBytes_ExhaustedBudget_RejectsNextStream()
    {
        using var budget = new PatchReadBudget(maxOutputBytes: 2, maxLineBytes: 100);
        var first = new PatchReadStream(budget);

        await Assert.ThrowsAsync<PatchReadLimitException>(() => WriteAsync(first, Bytes("abc")));

        var second = new PatchReadStream(budget);
        await Assert.ThrowsAsync<PatchReadLimitException>(() => WriteAsync(second, Bytes("x")));
        Assert.Empty(second.ToArray());
    }

    [Fact]
    public async Task LineBytes_ExactLimitThenLf_IsAccepted()
    {
        using var budget = new PatchReadBudget(maxOutputBytes: 100, maxLineBytes: 4);
        var stream = new PatchReadStream(budget);

        await WriteAsync(stream, Bytes("abcd\n"));
        await WriteAsync(stream, Bytes("efgh"));

        Assert.Equal("abcd\nefgh", Text(stream.ToArray()));
    }

    [Fact]
    public async Task LineBytes_OneByteOverLimit_ThrowsWithoutStoringIt()
    {
        using var budget = new PatchReadBudget(maxOutputBytes: 100, maxLineBytes: 4);
        var stream = new PatchReadStream(budget);

        await WriteAsync(stream, Bytes("abcd"));
        await Assert.ThrowsAsync<PatchReadLimitException>(() => WriteAsync(stream, Bytes("e")));

        Assert.Equal("abcd", Text(stream.ToArray()));
        Assert.True(budget.IsExhausted);
    }

    [Fact]
    public async Task LineBytes_Crlf_CountsCrOnly()
    {
        using var budget = new PatchReadBudget(maxOutputBytes: 100, maxLineBytes: 4);
        var stream = new PatchReadStream(budget);

        await WriteAsync(stream, Bytes("abc\r\n"));
        await WriteAsync(stream, Bytes("abc\r"));
        await Assert.ThrowsAsync<PatchReadLimitException>(() => WriteAsync(stream, Bytes("d")));

        Assert.Equal("abc\r\nabc\r", Text(stream.ToArray()));
    }

    [Fact]
    public async Task LineBytes_LfAndEmbeddedCr_AreHandled()
    {
        using var budget = new PatchReadBudget(maxOutputBytes: 100, maxLineBytes: 4);
        var stream = new PatchReadStream(budget);

        await WriteAsync(stream, Bytes("ab\rc"));
        await WriteAsync(stream, Bytes("\n\r\n\r\n\r\n"));
        await WriteAsync(stream, Bytes("abcd"));
        await Assert.ThrowsAsync<PatchReadLimitException>(() => WriteAsync(stream, Bytes("e")));

        Assert.Equal("ab\rc\n\r\n\r\n\r\nabcd", Text(stream.ToArray()));
    }

    [Fact]
    public async Task LineBytes_HugeLineWithoutSeparator_StopsAtLimit()
    {
        using var budget = new PatchReadBudget(maxOutputBytes: 1024 * 1024, maxLineBytes: 1024);
        var stream = new PatchReadStream(budget);
        var data = new byte[1024 * 1024];
        Array.Fill(data, (byte)'a');

        await Assert.ThrowsAsync<PatchReadLimitException>(() => WriteAsync(stream, data));

        Assert.Equal(1024, stream.ToArray().Length);
        Assert.Equal(1024, budget.UsedOutputBytes);
        Assert.True(budget.IsExhausted);
    }

    [Fact]
    public async Task Budget_IsSharedBetweenStreams_LineCountIsLocal()
    {
        using var budget = new PatchReadBudget(maxOutputBytes: 6, maxLineBytes: 3);
        var first = new PatchReadStream(budget);
        var second = new PatchReadStream(budget);

        await WriteAsync(first, Bytes("abc"));
        await WriteAsync(second, Bytes("def"));
        await Assert.ThrowsAsync<PatchReadLimitException>(() => WriteAsync(second, Bytes("g")));

        Assert.Equal("abc", Text(first.ToArray()));
        Assert.Equal("def", Text(second.ToArray()));
        Assert.Equal(6, budget.UsedOutputBytes);
        Assert.True(budget.IsExhausted);
    }

    [Fact]
    public async Task LineBytes_Utf8Characters_CountRawBytes()
    {
        using var budget = new PatchReadBudget(maxOutputBytes: 100, maxLineBytes: 2);
        var stream = new PatchReadStream(budget);

        await WriteAsync(stream, Bytes("П"));
        await Assert.ThrowsAsync<PatchReadLimitException>(() => WriteAsync(stream, Bytes("р")));

        Assert.Equal("П", Text(stream.ToArray()));
    }

    [Fact]
    public async Task Utf8_SplitBetweenWrites_KeepsBytes()
    {
        using var budget = new PatchReadBudget(maxOutputBytes: 100, maxLineBytes: 100);
        var stream = new PatchReadStream(budget);
        var bytes = Bytes("Привет, мир!");

        foreach (var value in bytes)
        {
            await WriteAsync(stream, [value]);
        }

        Assert.Equal("Привет, мир!", Text(stream.ToArray()));
    }

    [Fact]
    public async Task Timeout_MakesBudgetTerminal()
    {
        using var budget = new PatchReadBudget(timeout: TimeSpan.FromMilliseconds(50));
        await WaitForTimeoutAsync(budget);
        var stream = new PatchReadStream(budget);

        await Assert.ThrowsAsync<PatchReadTimedOutException>(() => WriteAsync(stream, Bytes("a")));

        Assert.True(budget.IsTimedOut);
        var second = new PatchReadStream(budget);
        await Assert.ThrowsAsync<PatchReadTimedOutException>(() => WriteAsync(second, Bytes("b")));
    }

    [Fact]
    public async Task CallerCancellation_TakesPriorityOverLimit()
    {
        using var budget = new PatchReadBudget(maxOutputBytes: 2, maxLineBytes: 100);
        var first = new PatchReadStream(budget);
        await Assert.ThrowsAsync<PatchReadLimitException>(() => WriteAsync(first, Bytes("abc")));
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var second = new PatchReadStream(budget);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => second.WriteAsync(Bytes("x"), cancellation.Token).AsTask());
    }

    [Fact]
    public async Task CallerCancellation_TakesPriorityOverTimeout()
    {
        using var budget = new PatchReadBudget(timeout: TimeSpan.FromMilliseconds(50));
        await WaitForTimeoutAsync(budget);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var stream = new PatchReadStream(budget);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => stream.WriteAsync(Bytes("x"), cancellation.Token).AsTask());
    }

    [Fact]
    public void StreamShape_IsWriteOnlyAndFlushIsNoOp()
    {
        using var budget = new PatchReadBudget();
        var stream = new PatchReadStream(budget);

        Assert.False(stream.CanRead);
        Assert.False(stream.CanSeek);
        Assert.True(stream.CanWrite);
        stream.Flush();
        Assert.Empty(stream.ToArray());
    }

    private static byte[] Bytes(string value) => Encoding.UTF8.GetBytes(value);

    private static string Text(byte[] value) => Encoding.UTF8.GetString(value);

    private static async Task WriteAsync(PatchReadStream stream, byte[] data)
    {
        await stream.WriteAsync(data, CancellationToken.None);
    }

    private static async Task WaitForTimeoutAsync(PatchReadBudget budget)
    {
        var timedOut = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = budget.TimeoutToken.Register(() => timedOut.TrySetResult());
        await timedOut.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(budget.IsTimedOut);
    }
}
