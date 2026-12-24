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
        var items = scan.Files.Select(path => $"{path} (untracked)")
            .Concat(changes
                .Where(change => change.Status != FileChangeStatus.Untracked && !untracked.Contains(change.Path))
                .Select(change => change.Path)
                .Distinct(StringComparer.Ordinal))
            .ToList();
        var listNote = items.Count > 0 ? $"Files that {(scan.MayKeepSome ? "can" : "will")} be lost are listed below. " : string.Empty;
        var trashNote = untracked.Count switch
        {
            0 => string.Empty,
            1 => $"1 of them is untracked, so git has no copy. Woodpile moves it to the {trashName} first. ",
            _ => $"{untracked.Count} of them are untracked, so git has no copy. Woodpile moves them to the {trashName} first. ",
        };
        return new ResetQuestion(
            $"Reset current branch and discard changes to {target}?",
            $"{listNote}{trashNote}{BackupNote}{PushNote(onRemote)}",
            items.Count > 0 ? items : null);
    }

    private static string PushNote(bool? onRemote) => onRemote switch
    {
        true => " The branch is already pushed. You will need a force push.",
        null => " Woodpile could not check if the branch is on a remote. If it is, you will need a force push.",
        _ => string.Empty,
    };
}
