namespace Woodpile.App.ViewModels.Dialogs;

/// <param name="ConflictFiles">The files that the merge would leave with a conflict. Null when there is none or it is not known.</param>
public sealed record MergeDialogRequest(string SourceLabel, string CurrentBranch, IReadOnlyList<string>? ConflictFiles = null);
