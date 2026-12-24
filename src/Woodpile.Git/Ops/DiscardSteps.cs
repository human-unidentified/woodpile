using Woodpile.Git.Running;
using Woodpile.Platform.Shell;

namespace Woodpile.Git.Ops;

/// <summary>Counts what a discard has done, so that a failure can say it.</summary>
internal sealed class DiscardSteps(IReadOnlyList<string> newFiles, int trackedCount)
{
    private int _inBin;
    private bool _restoring;

    public void FileIsInBin() => _inBin++;

    public void RestoreStarts() => _restoring = true;

    public DiscardException Failed(Exception exception)
    {
        var stoppedAt = _inBin < newFiles.Count ? newFiles[_inBin] : null;
        // A folder can be in the bin in part.
        var nothingDone = _inBin == 0 && !_restoring && stoppedAt?.EndsWith('/') != true;
        var text = new List<string> { nothingDone ? "Nothing was discarded." : "The discard is not complete." };
        if (_inBin > 0)
        {
            text.Add(BinText());
        }

        if (stoppedAt is not null)
        {
            text.Add($"'{stoppedAt}' was not moved to the {PlatformShell.TrashName}.");
        }

        if (_restoring)
        {
            text.Add("Git did not restore every file. The list of changes shows what is left.");
        }
        else if (!nothingDone && trackedCount > 0)
        {
            text.Add("The edits in the tracked files were not discarded.");
        }

        return new DiscardException($"{string.Join(' ', text)}\n{Reason(exception)}", exception);
    }

    private string BinText()
    {
        var count = _inBin < newFiles.Count ? $"{_inBin} of {newFiles.Count}" : $"{_inBin}";
        return newFiles.Count == 1
            ? $"1 new file is in the {PlatformShell.TrashName}."
            : $"{count} new files {(_inBin == 1 ? "is" : "are")} in the {PlatformShell.TrashName}.";
    }

    private static string Reason(Exception exception) =>
        exception is GitException git && git.StandardError.Trim() is { Length: > 0 } error ? error : exception.Message;
}
