using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels.Dialogs;

public sealed record StashFileDialogRequest(string Stash, IReadOnlyList<StashFile> Files);
