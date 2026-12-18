namespace Woodpile.App.ViewModels;

public sealed record FileChangeItem(string Path, char Status, bool IsStaged)
{
    public string Label => $"{Status}  {Path}";

    public string StatusText => Status.ToString();

    public bool IsAdded => Status is 'A' or '?';

    public bool IsModified => Status is 'M' or 'T' or 'U';

    public bool IsDeleted => Status == 'D';

    public bool IsRenamed => Status is 'R' or 'C';
}
