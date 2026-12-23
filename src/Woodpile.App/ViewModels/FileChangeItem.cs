namespace Woodpile.App.ViewModels;

public sealed record FileChangeItem(string Path, string? OldPath, char Status, bool IsStaged)
{
    /// <summary>The old path of an unstaged rename.</summary>
    public string? MovedFrom { get; init; }

    public string DisplayPath => IsRenamed && !string.IsNullOrEmpty(OldPath)
        ? $"{OldPath} -> {Path}"
        : Path;

    public string ToolTipText => $"{DisplayPath}\nDouble-click to open in editor";

    public string Label => $"{Status}  {DisplayPath}";

    public string StatusText => Status.ToString();

    public bool IsAdded => Status is 'A' or '?';

    public bool IsModified => Status is 'M' or 'T' or 'U';

    public bool IsDeleted => Status == 'D';

    public bool IsRenamed => Status is 'R' or 'C';

    /// <summary>
    /// Git has no content of the file: it is untracked, or only its name is in the index ("git add -N").
    /// </summary>
    public bool IsNewOnDisk => Status == '?' || (!IsStaged && Status is 'A' or 'R' or 'C');
}
