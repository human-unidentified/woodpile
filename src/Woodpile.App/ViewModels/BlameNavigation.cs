namespace Woodpile.App.ViewModels;

/// <summary>The back and forward steps between blame targets, like a browser history.</summary>
public sealed class BlameNavigation
{
    private readonly List<BlameTarget> _steps = [];
    private int _index = -1;

    public BlameTarget? Current => _index >= 0 ? _steps[_index] : null;

    public bool CanGoBack => _index > 0;

    public bool CanGoForward => _index >= 0 && _index < _steps.Count - 1;

    /// <summary>Opens a new step and drops all forward steps. <paramref name="currentLine"/> is where the user was in the old step.</summary>
    public void Push(BlameTarget target, int currentLine)
    {
        RememberLine(currentLine);
        if (_index < _steps.Count - 1)
        {
            _steps.RemoveRange(_index + 1, _steps.Count - _index - 1);
        }

        _steps.Add(target);
        _index = _steps.Count - 1;
    }

    public BlameTarget? Back(int currentLine) => Move(-1, currentLine);

    public BlameTarget? Forward(int currentLine) => Move(1, currentLine);

    public void Clear()
    {
        _steps.Clear();
        _index = -1;
    }

    private BlameTarget? Move(int delta, int currentLine)
    {
        var next = _index + delta;
        if (next < 0 || next >= _steps.Count)
        {
            return null;
        }

        RememberLine(currentLine);
        _index = next;
        return _steps[_index];
    }

    private void RememberLine(int line)
    {
        if (_index >= 0 && line > 0)
        {
            _steps[_index] = _steps[_index] with { Line = line };
        }
    }
}
