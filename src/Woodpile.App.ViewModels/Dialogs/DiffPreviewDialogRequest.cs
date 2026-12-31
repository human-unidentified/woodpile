using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels.Dialogs;

/// <param name="ShowAnyway">Reads all of the diff. The dialog offers it when the lines leave a large file out.</param>
public sealed record DiffPreviewDialogRequest(
    string Title,
    string Header,
    IReadOnlyList<DiffLine> Lines,
    Func<Task<IReadOnlyList<DiffLine>>>? ShowAnyway = null);
