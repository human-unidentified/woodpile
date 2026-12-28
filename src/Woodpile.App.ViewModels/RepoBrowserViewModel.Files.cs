using Woodpile.App.ViewModels.Flows;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels;

public sealed partial class RepoBrowserViewModel
{
    public RepoSession Session => _session;

    public FileActionsFlow? FileActions => _dependencies?.FileActions;

    public string EditorCommand => _dependencies?.EditorCommand ?? string.Empty;

    /// <summary>The HEAD commit SHA from the tab data. Used for enabled states without a git call.</summary>
    public string? HeadSha => _host.HeadCommitSha;

    public CancellationToken LifetimeToken => _lifetime.Token;

    private string _fileActionStatus = string.Empty;

    public string FileActionStatus => _fileActionStatus;

    public bool HasFileActionStatus => _fileActionStatus.Length > 0;

    public void SetFileActionStatus(string text)
    {
        if (_disposed)
        {
            return;
        }

        if (SetField(ref _fileActionStatus, text, nameof(FileActionStatus)))
        {
            OnPropertyChanged(nameof(HasFileActionStatus));
        }
    }

    public void ReportStatus(string text) => SetFileActionStatus(text);

    /// <summary>Captures the selected node before any dialog or wait. Null when the repository is not available.</summary>
    public RepositoryFileSnapshot? CaptureFileSnapshot()
    {
        if (_disposed || !_isAvailable || _commitSha.Length == 0)
        {
            return null;
        }

        if (_isRootSelected || _selectedRow is not { } row)
        {
            return new RepositoryFileSnapshot(
                _session.RepoPath, _commitSha, string.Empty, string.Empty, null, TreeEntryKind.Tree);
        }

        return new RepositoryFileSnapshot(
            _session.RepoPath, _commitSha, row.Oid, row.Path, row.Size, row.Kind, Mode: row.Mode);
    }

    public WorkingFileCheck CheckWorkingFile(string path) =>
        RepositoryPathSafety.CheckWorkingFile(_session.RepoPath, path);

    public bool CanShowFileActions => !_disposed && _isAvailable && !_isRootSelected && _selectedRow is { IsFolder: false };

    public string FileActionsToolTip =>
        !_isAvailable ? "The repository is not available."
        : !CanShowFileActions ? "Select a file to open, save or copy it."
        : "Open, save or copy the selected file.";
}
