using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels.Dialogs;

public sealed record DiscardCopiesDialogResult(DiscardCopyActionKind Kind, DiscardCopy Copy);
