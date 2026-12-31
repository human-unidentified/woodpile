using System.Diagnostics.CodeAnalysis;

namespace Woodpile.App.ViewModels;

/// <summary>The write commands of a tab that wait for the queue of the repository. Use it on the UI thread.</summary>
[SuppressMessage("Design", "CA1001", Justification = "A command can still ask for the queue after the tab closed, and the source has no timer to free.")]
public sealed class QueuedCommands
{
    private CancellationTokenSource _wait = new();

    public int Count { get; set; }

    public CancellationToken Token => _wait.Token;

    public bool IsDropped => _wait.IsCancellationRequested;

    /// <summary>The tab or the window closes: the waiting commands and later ones do not run. A command that runs goes on to its end.</summary>
    public void Drop() => _wait.Cancel();

    /// <summary>The user cancelled the close. The dropped commands stay dropped.</summary>
    public void AcceptAgain()
    {
        if (IsDropped)
        {
            _wait = new CancellationTokenSource();
        }
    }
}
