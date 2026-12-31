using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels.Dialogs;

/// <param name="States">One state for each copy, in the same order.</param>
public sealed record DiscardCopiesDialogRequest(
    IReadOnlyList<DiscardCopy> Copies,
    IReadOnlyList<DiscardCopyState> States);
