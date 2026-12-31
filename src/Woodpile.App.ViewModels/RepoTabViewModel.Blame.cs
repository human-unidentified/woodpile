using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Git.Blame;
using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    [ObservableProperty]
    private bool _isBlameView;

    public BlameViewModel Blame { get; }

    public async Task OpenBlameAsync(BlameTarget target)
    {
        if (_disposed)
        {
            return;
        }

        IsBlameView = true;
        await Blame.OpenAsync(target);
    }

    public void CloseBlame()
    {
        IsBlameView = false;
        Blame.Reset();
    }

    /// <summary>Blame of the file on disk. A new file, a deleted file and a submodule have no blame.</summary>
    public static BlameTarget? BlameTargetFor(FileChangeItem change) =>
        change.IsSubmodule || change.Status is FileChangeStatus.Untracked or FileChangeStatus.Deleted
            ? null
            : new BlameTarget(change.Path);

    /// <summary>
    /// Blame of a file of the selected commit, or of the newer commit when two commits are compared.
    /// A file that the commit deleted is annotated in the parent commit.
    /// </summary>
    public (BlameTarget Target, string MenuText)? BlameTargetFor(CommitFileItem file)
    {
        var sha = CommitDetails.IsComparingCommits ? CommitDetails.ComparisonToSha : CommitDetails.SelectedCommit?.Sha;
        if (string.IsNullOrEmpty(sha) || file.Kind == TreeEntryKind.Submodule)
        {
            return null;
        }

        if (CommitDetails.IsComparingCommits)
        {
            return file.IsDeleted ? null : (new BlameTarget(file.Path, sha), "Blame at newer commit");
        }

        return file.IsDeleted
            ? (new BlameTarget(file.Path, sha + "^"), "Blame before this commit")
            : (new BlameTarget(file.Path, sha), "Blame at this commit");
    }

    private void ShowCommitFromBlame(string sha)
    {
        _ui.Observe(SelectCommitByShaAsync(sha), "Show commit from blame");
    }
}
