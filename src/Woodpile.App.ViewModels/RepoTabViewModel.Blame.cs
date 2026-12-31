using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Git.Blame;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    [ObservableProperty]
    private bool _isBlameView;

    public BlameViewModel Blame { get; }

    public bool CanBlameSelectedChange => ChangeBlameReason is null;

    public string ChangeBlameToolTip => ChangeBlameReason ?? CommitDetailsViewModel.BlameTip;

    private string? ChangeBlameReason => ToolChange is { } change
        ? BlameTargetRule.For(change, StagedChanges.FirstOrDefault(staged => staged.Path == change.Path)).Reason
        : "Select one file to blame.";

    public async Task OpenBlameAsync(BlameTarget target)
    {
        if (_disposed)
        {
            return;
        }

        IsBlameView = true;
        await Blame.OpenAsync(target);
    }

    /// <summary>Blame of a file of Changes or of the commit details, with the other files next to it.</summary>
    public async Task OpenBlameForFileAsync(string path)
    {
        var fromChanges = IsChangesView;
        var sha = CommitDetails.IsComparingCommits ? CommitDetails.ComparisonToSha : CommitDetails.SelectedCommit?.Sha;
        var files = fromChanges ? BlameFilesViewModel.ForChanges(StagedChanges, UnstagedChanges)
            : sha is null ? []
            : BlameFilesViewModel.ForCommit(CommitDetails.CommitFiles, sha, CommitDetails.IsComparingCommits);
        if (_disposed || files.All(file => file.Path != path))
        {
            return;
        }

        IsBlameView = true;
        await Blame.OpenFromListAsync(files, path, fromChanges);
    }

    /// <summary>Close and Esc: the screen below selects the file that the user looked at last.</summary>
    public void LeaveBlame()
    {
        var path = Blame.FileList.MovedTo;
        var fromChanges = Blame.FileList.FromChanges;
        CloseBlame();
        if (path is null)
        {
            return;
        }

        if (fromChanges)
        {
            SelectChangeFile(path);
        }
        else
        {
            CommitDetails.SelectCommitFile(path);
        }
    }

    public void CloseBlame()
    {
        IsBlameView = false;
        Blame.Reset();
    }

    /// <summary>Null when Blame has nothing to show for the change.</summary>
    public static BlameTarget? BlameTargetFor(FileChangeItem change) => BlameTargetRule.For(change).Target;

    /// <summary>
    /// Blame of a file of the selected commit, or of the newer commit when two commits are compared.
    /// A file that the commit deleted is annotated in the parent commit.
    /// </summary>
    public (BlameTarget Target, string MenuText)? BlameTargetFor(CommitFileItem file)
    {
        var sha = CommitDetails.IsComparingCommits ? CommitDetails.ComparisonToSha : CommitDetails.SelectedCommit?.Sha;
        if (string.IsNullOrEmpty(sha))
        {
            return null;
        }

        var comparing = CommitDetails.IsComparingCommits;
        if (BlameTargetRule.For(file, sha, comparing).Target is not { } target)
        {
            return null;
        }

        return (target, comparing ? "Blame at newer commit" : file.IsDeleted ? "Blame before this commit" : "Blame at this commit");
    }

    private void ShowCommitFromBlame(string sha)
    {
        _ui.Observe(SelectCommitByShaAsync(sha), "Show commit from blame");
    }
}
