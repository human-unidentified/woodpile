namespace Woodpile.App.ViewModels;

/// <summary>Runs a check one at a time. Requests during a run together ask for one more run.</summary>
internal sealed class JoinedCheck
{
    private CancellationTokenSource? _current;
    private bool _again;

    /// <param name="holds">False ends the run.</param>
    /// <param name="failed">Runs after a check that did not hold, when nothing cancelled it.</param>
    public async Task RequestAsync(Func<CancellationToken, Task<bool>> holds, Func<Task> failed)
    {
        if (_current is not null)
        {
            _again = true;
            return;
        }

        using var current = _current = new CancellationTokenSource();
        var token = current.Token;
        bool held;
        try
        {
            do
            {
                _again = false;
                held = await holds(token);
                token.ThrowIfCancellationRequested();
            }
            while (held && _again);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            if (ReferenceEquals(_current, current))
            {
                _current = null;
            }
        }

        if (!held)
        {
            await failed();
        }
    }

    public void Cancel()
    {
        var current = _current;
        _current = null;
        current?.Cancel();
    }
}
