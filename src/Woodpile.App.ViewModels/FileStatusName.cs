namespace Woodpile.App.ViewModels;

/// <summary>Names the status letter of a file, for the tooltip of its icon and for screen readers.</summary>
public static class FileStatusName
{
    public static string Of(string letter) => letter switch
    {
        "A" => "Added",
        "D" => "Deleted",
        "R" => "Renamed",
        "C" => "Copied",
        "T" => "Type changed",
        "U" => "Conflict",
        "?" => "Untracked",
        _ => "Modified",
    };
}
