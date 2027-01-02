using Woodpile.Git.Model;
using Woodpile.Platform.Text;

namespace Woodpile.App.ViewModels;

public sealed partial class FileHistoryViewModel
{
    public string CurrentPath => _currentQuery?.Path ?? string.Empty;

    public TreeEntryKind CurrentKind => _currentQuery?.IsSubmodule == true ? TreeEntryKind.Submodule : TreeEntryKind.Blob;

    public string? FixedCommitSha
    {
        get
        {
            if (_currentQuery is not { } query)
            {
                return null;
            }

            var revision = query.Revision;
            return revision.Length is 40 or 64 && revision.All(Uri.IsHexDigit)
                ? revision.ToLowerInvariant()
                : null;
        }
    }

    public bool CanOpenInBrowser => !_disposed && IsOpen && CurrentPath.Length > 0;

    public string BrowserOpenToolTip
    {
        get
        {
            var path = DisplayText.EscapeForDisplay(CurrentPath);
            if (FixedCommitSha is { } sha)
            {
                var shortSha = ShaText.ShortSha(sha);
                return $"Open the history of {path} at commit {shortSha} in Browse files.";
            }

            return $"Open the history of {path} at HEAD in Browse files.";
        }
    }

    internal void NotifyBrowserActionChanged()
    {
        OnPropertyChanged(nameof(CurrentPath));
        OnPropertyChanged(nameof(FixedCommitSha));
        OnPropertyChanged(nameof(CanOpenInBrowser));
        OnPropertyChanged(nameof(BrowserOpenToolTip));
    }
}
