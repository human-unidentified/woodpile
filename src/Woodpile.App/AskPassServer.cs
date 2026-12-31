using System.Diagnostics.CodeAnalysis;
using Woodpile.App.ViewModels;
using Woodpile.Git.Running;
using Woodpile.Platform.Pipes;

namespace Woodpile.App;

/// <summary>Gets the questions of git and ssh from <see cref="AskPassHelper"/> and shows them one after another.</summary>
internal sealed class AskPassServer : IDisposable
{
    private readonly Func<AskPassQuestion, CancellationToken, Task<string?>> _show;
    [SuppressMessage("Usage", "CA2213", Justification = "A question that is open during Dispose still releases the semaphore.")]
    private readonly SemaphoreSlim _oneAtATime = new(1);
    private readonly LocalPipeServer _pipe;
    private readonly HashSet<string> _refused = [];

    public AskPassServer(string helperPath, Func<AskPassQuestion, CancellationToken, Task<string?>> show)
    {
        _show = show;
        _pipe = new LocalPipeServer(AnswerAsync);
        AskPass = new AskPass(helperPath, _pipe.PipeName, _pipe.Token);
    }

    public AskPass AskPass { get; }

    // Test seam (InternalsVisibleTo): a question arrived. True: it waits for an earlier one.
    internal Action<bool>? QuestionArrived { get; set; }

    public static string Pack(string command, string folder, string prompt) => command + "\0" + folder + "\0" + prompt;

    public void Dispose() => _pipe.Dispose();

    private async Task<string?> AnswerAsync(string message, CancellationToken cancellationToken)
    {
        var parts = message.Split('\0', 3);
        if (parts.Length != 3)
        {
            return null;
        }

        var turn = _oneAtATime.WaitAsync(cancellationToken);
        QuestionArrived?.Invoke(!turn.IsCompleted);
        await turn.ConfigureAwait(false);
        try
        {
            // Ssh asks again after a refused answer. One Cancel refuses all questions of the git command.
            var command = parts[0];
            if (_refused.Contains(command))
            {
                return null;
            }

            var answer = await _show(AskPassQuestion.Parse(parts[1], parts[2]), cancellationToken).ConfigureAwait(false);
            if (answer is null)
            {
                _refused.Add(command);
            }

            return answer;
        }
        finally
        {
            _oneAtATime.Release();
        }
    }
}
