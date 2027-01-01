namespace Woodpile.App.ViewModels;

/// <summary>Size, place and file list width of a commit window. A <c>null</c> value means "not saved yet".</summary>
public sealed record CommitWindowState(int? X, int? Y, double? Width, double? Height, bool Maximized, double FilesWidth)
{
    public static CommitWindowState Default { get; } = new(null, null, null, null, false, 0);
}
