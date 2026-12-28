namespace Woodpile.App.ViewModels;

/// <summary>One file path found by the file filter of Browse files.</summary>
public sealed class RepoFileMatch
{
    public RepoFileMatch(string path)
    {
        Path = path;
        DisplayPath = DisplayText.EscapeForDisplay(path);
    }

    /// <summary>The repository-relative path as git returned it. Actions use this value.</summary>
    public string Path { get; }

    /// <summary>The path with control characters escaped, for display and the tooltip.</summary>
    public string DisplayPath { get; }

    public string PathToolTip => DisplayPath;

    public override string ToString() => DisplayPath;
}
