using Woodpile.Core.Blame;
using CommunityToolkit.Mvvm.ComponentModel;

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

    /// <summary>Blame of the file on disk. A new file and a deleted file have no blame.</summary>
    public static BlameTarget? BlameTargetFor(FileChangeItem change) =>
        change.Status is '?' or 'D' ? null : new BlameTarget(change.Path);

    /// <summary>
    /// Blame of a file of the selected commit, or of the newer commit when two commits are compared.
    /// A file that the commit deleted is annotated in the parent commit.
    /// </summary>
    public (BlameTarget Target, string MenuText)? BlameTargetFor(CommitFileItem file)
    {
        var sha = IsComparingCommits ? _comparisonToSha : SelectedCommit?.Sha;
        if (string.IsNullOrEmpty(sha))
        {
            return null;
        }

        if (IsComparingCommits)
        {
            return file.IsDeleted ? null : (new BlameTarget(file.Path, sha), "Blame at newer commit");
        }

        return file.IsDeleted
            ? (new BlameTarget(file.Path, sha + "^"), "Blame before this commit")
            : (new BlameTarget(file.Path, sha), "Blame at this commit");
    }

    private void ShowCommitFromBlame(string sha)
    {
        CloseBlame();
        CloseFileHistory();
        IsChangesView = false;
        App.FireAndForget(SelectCommitByShaAsync(sha), "Show commit from blame");
    }
}
