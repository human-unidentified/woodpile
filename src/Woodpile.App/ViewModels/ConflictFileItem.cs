namespace Woodpile.App.ViewModels;

public sealed record ConflictFileItem(
    string Path,
    bool IsResolved = false,
    string OursLabel = "",
    string TheirsLabel = "")
{
    public bool IsOpen => !IsResolved;

    public string Directory
    {
        get
        {
            var slash = Path.LastIndexOf('/');
            return slash < 0 ? string.Empty : Path[..(slash + 1)];
        }
    }

    public string FileName => Path[Directory.Length..];
}
