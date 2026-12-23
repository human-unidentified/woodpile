using System.IO.Pipes;

namespace Woodpile.Platform.Pipes;

public static class LocalPipeClient
{
    private static readonly TimeSpan ConnectLimit = TimeSpan.FromSeconds(5);

    /// <summary>Sends one question to a <see cref="LocalPipeServer"/>. Null means that there is no answer, for any reason.</summary>
    public static async Task<string?> AskAsync(
        string pipeName,
        string token,
        string question,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var pipe = new NamedPipeClientStream(
                ".",
                pipeName,
                PipeDirection.InOut,
                OperatingSystem.IsWindows() ? PipeOptions.Asynchronous : PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await using (pipe.ConfigureAwait(false))
            {
                await pipe.ConnectAsync(ConnectLimit, cancellationToken).ConfigureAwait(false);
                if (OperatingSystem.IsWindows() && !WindowsPipeAccess.IsOwnedByCurrentUser(pipe))
                {
                    return null;
                }

                await PipeText.WriteAsync(pipe, token, cancellationToken).ConfigureAwait(false);
                await PipeText.WriteAsync(pipe, question, cancellationToken).ConfigureAwait(false);
                return await PipeText.ReadAsync(pipe, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception
            is IOException or TimeoutException or UnauthorizedAccessException or OperationCanceledException)
        {
            return null;
        }
    }
}
