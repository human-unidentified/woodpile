using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    public static ExternalDiffRequest ExternalDiffRequestFor(FileChangeItem change) =>
        ExternalDiffRequest.Working(change.Path, change.OldPath, change.IsStaged);

    public ExternalDiffRequest? ExternalDiffRequestFor(CommitFileItem file)
    {
        if (CommitDetails.IsComparingCommits)
        {
            return CommitDetails.ComparisonFromSha is { } from && CommitDetails.ComparisonToSha is { } to
                ? ExternalDiffRequest.Comparison(file.Path, file.OldPath, from, to)
                : null;
        }

        return CommitDetails.SelectedCommit is { } commit
            ? ExternalDiffRequest.Commit(file.Path, file.OldPath, commit.Sha)
            : null;
    }

    public ExternalDiffRequest? SelectedExternalDiffRequest()
    {
        if (IsBlameView)
        {
            return null;
        }

        if (IsFileHistoryView)
        {
            return FileHistory.SelectedEntry is { } entry
                ? ExternalDiffRequest.Commit(entry.Path, null, entry.Sha)
                : null;
        }

        if (IsChangesView)
        {
            return ToolChange is { } change ? ExternalDiffRequestFor(change) : null;
        }

        return !CommitDetails.IsCommitFilesStale && CommitDetails.SelectedCommitFile is { } file ? ExternalDiffRequestFor(file) : null;
    }
}
