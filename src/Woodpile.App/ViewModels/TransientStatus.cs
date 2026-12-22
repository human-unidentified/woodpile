namespace Woodpile.App.ViewModels;

/// <summary>
/// The status text of background work, such as a history load. It covers the result of a command and gives it back
/// when the work ends, so a stash name is not lost.
/// </summary>
public sealed class TransientStatus
{
    private string _shown = string.Empty;
    private string _covered = string.Empty;

    /// <returns>The new status bar text.</returns>
    public string Apply(string current, string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return current == _shown ? _covered : current;
        }

        if (current != _shown)
        {
            _covered = current;
        }

        _shown = text;
        return text;
    }
}
