namespace Woodpile.App.ViewModels;

public sealed record DiffSampleLine(DiffLineKind Kind, int? OldLine, int? NewLine, string Text);
