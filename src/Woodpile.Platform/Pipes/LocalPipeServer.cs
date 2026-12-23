using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;

namespace Woodpile.Platform.Pipes;

/// <summary>
/// Answers questions of our own child processes on this computer. Only the current user can connect, and a
/// client without the token gets no answer.
/// </summary>
public sealed class LocalPipeServer : IDisposable
{
    private static readonly TimeSpan TransferLimit = TimeSpan.FromSeconds(10);

    private readonly Func<string, CancellationToken, Task<string?>> _answer;
    private readonly byte[] _token;
    private readonly CancellationTokenSource _stop = new();

    /// <param name="answer">Its token is cancelled when the client is gone. Null refuses the question.</param>
    public LocalPipeServer(Func<string, CancellationToken, Task<string?>> answer)
    {
        _answer = answer;
        Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        _token = Encoding.UTF8.GetBytes(Token);
        // A short name: on Linux and macOS it becomes a socket path, which has a limit of about 100 characters.
        PipeName = "woodpile-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
        _ = AcceptAsync(CreatePipe(), _stop.Token);
    }

    public string PipeName { get; }

    public string Token { get; }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }

    private NamedPipeServerStream CreatePipe() => OperatingSystem.IsWindows()
        ? WindowsPipeAccess.CreateServer(PipeName)
        : new(
            PipeName,
            PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    private async Task AcceptAsync(NamedPipeServerStream pipe, CancellationToken stop)
    {
        while (true)
        {
            try
            {
                await pipe.WaitForConnectionAsync(stop).ConfigureAwait(false);
                _ = ServeAsync(pipe, stop);
            }
            catch (OperationCanceledException)
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // This client left at once or is another user. The next one gets a new pipe.
                await pipe.DisposeAsync().ConfigureAwait(false);
            }

            pipe = CreatePipe();
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken stop)
    {
        await using (pipe.ConfigureAwait(false))
        {
            try
            {
                string? question;
                using (var readLimit = CancellationTokenSource.CreateLinkedTokenSource(stop))
                {
                    readLimit.CancelAfter(TransferLimit);
                    var token = await PipeText.ReadAsync(pipe, readLimit.Token).ConfigureAwait(false);
                    if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(token ?? string.Empty), _token))
                    {
                        return;
                    }

                    question = await PipeText.ReadAsync(pipe, readLimit.Token).ConfigureAwait(false);
                }

                using var client = CancellationTokenSource.CreateLinkedTokenSource(stop);
                var clientGone = WaitForEndAsync(pipe, stop);
                var answer = _answer(question ?? string.Empty, client.Token);
                if (await Task.WhenAny(answer, clientGone).ConfigureAwait(false) == clientGone)
                {
                    await client.CancelAsync().ConfigureAwait(false);
                    await answer.ConfigureAwait(false);
                    return;
                }

                await PipeText.WriteAsync(pipe, await answer.ConfigureAwait(false), stop).ConfigureAwait(false);
                // The client reads the answer and leaves. An earlier close could drop the answer.
                await clientGone.WaitAsync(TransferLimit, stop).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or OperationCanceledException or TimeoutException)
            {
            }
        }
    }

    private static async Task WaitForEndAsync(NamedPipeServerStream pipe, CancellationToken stop)
    {
        try
        {
            // The client sends nothing after its question, so this read ends only when the client is gone.
            await pipe.ReadAsync(new byte[1], stop).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or OperationCanceledException)
        {
        }
    }
}
