using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels;

/// <summary>The texts of the question before a reset.</summary>
public sealed record ResetQuestion(string Question, string Detail, IReadOnlyList<string>? Items)
{
    private const string BackupNote = "A backup ref is created first.";

    /// <param name="onRemote">Null when Woodpile could not check it.</param>
    public static ResetQuestion Move(string branch, string target, string changesNote, bool? onRemote) =>
        new($"Move {branch} to {target}?", $"{changesNote} {BackupNote}{PushNote(onRemote)}", null);

    /// <param name="onRemote">Null when Woodpile could not check it.</param>
    public static ResetQuestion Hard(
        string target,
        IReadOnlyList<FileChange> changes,
        ResetScan scan,
        string trashName,
        bool? onRemote)
    {
        var untracked = scan.Files.ToHashSet(StringComparer.Ordinal);
        // The dialog shows only the first items, so the files that git cannot bring back come first.
        var tracked = changes
            .Where(change => change.Status != FileChangeStatus.Untracked && !untracked.Contains(change.Path))
            .Select(change => change.Path)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var items = scan.Files.Select(path => $"{path} (untracked)").Concat(tracked).ToList();
        return new ResetQuestion(
            $"Reset the current branch to {target} and discard local changes?",
            $"{LossNote(tracked.Count, untracked, scan.MayKeepSome, trashName)}A backup ref keeps the current commit.{PushNote(onRemote)}",
            items.Count > 0 ? items : null);
    }

    private static string LossNote(int trackedCount, IReadOnlySet<string> untracked, bool mayKeepSome, string trashName)
    {
        var count = untracked.Count;
        if (count == 0)
        {
            return trackedCount == 0
                ? string.Empty
                : $"Your edits in the {(trackedCount == 1 ? "file" : "files")} below will be lost for ever. ";
        }

        var folders = untracked.Count(path => path.EndsWith('/'));
        var them = count == 1 ? "it" : "them";
        string subject;
        if (trackedCount > 0)
        {
            subject = $"{count} of the {(folders > 0 ? "items" : "files")} below {(count == 1 ? "is" : "are")} not in git";
        }
        else
        {
            var noun = folders == 0 ? "file" : folders == count ? "folder" : "item";
            subject = count == 1 ? $"This {noun} is not in git" : $"These {noun}s are not in git";
        }

        // Woodpile moves all of them, also when git would keep some of them outside a sparse checkout.
        var move = mayKeepSome
            ? $"{subject}. The reset can overwrite {them}, so Woodpile moves {them} to the {trashName} first. "
            : $"{subject}, so Woodpile moves {them} to the {trashName} before the reset. ";
        return trackedCount == 0
            ? move
            : $"{move}Your edits in the other {(trackedCount == 1 ? "file" : "files")} will be lost for ever. ";
    }

    private static string PushNote(bool? onRemote) => onRemote switch
    {
        true => " The branch is already pushed. You will need a force push.",
        null => " Woodpile could not check if the branch is on a remote. If it is, you will need a force push.",
        _ => string.Empty,
    };
}
