using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    public static ExternalDiffRequest ExternalDiffRequestFor(FileChangeItem change) =>
        ExternalDiffRequest.Working(change.Path, change.OldPath, change.IsStaged);

    public ExternalDiffRequest? ExternalDiffRequestFor(CommitFileItem file)
    {
        if (IsComparingCommits)
        {
            return _comparisonFromSha is { } from && _comparisonToSha is { } to
                ? ExternalDiffRequest.Comparison(file.Path, file.OldPath, from, to)
                : null;
        }

        return SelectedCommit is { } commit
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
            return SelectedFileHistoryEntry is { } entry
                ? ExternalDiffRequest.Commit(entry.Path, null, entry.Sha)
                : null;
        }

        if (IsChangesView)
        {
            return SelectedChange is { } change ? ExternalDiffRequestFor(change) : null;
        }

        return !IsCommitFilesStale && SelectedCommitFile is { } file ? ExternalDiffRequestFor(file) : null;
    }
}
