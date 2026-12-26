using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels.Dialogs;

public sealed record DiffPreviewDialogRequest(string Title, string Header, IReadOnlyList<DiffLine> Lines);
