namespace Woodpile.App.ViewModels;

/// <summary>A folder of a sidebar ref tree: its section and the path inside the section.</summary>
public readonly record struct SidebarFolderKey(RefTreeSection Section, string Path)
{
    public static SidebarFolderKey Parse(string value) =>
        TryParse(value, out var key)
            ? key
            : throw new ArgumentException($"Unknown sidebar folder key \"{value}\".", nameof(value));

    public static bool TryParse(string value, out SidebarFolderKey key)
    {
        var slash = value.IndexOf('/');
        if (slash <= 0)
        {
            key = default;
            return false;
        }

        RefTreeSection? section = value[..slash] switch
        {
            "heads" => RefTreeSection.Heads,
            "remotes" => RefTreeSection.Remotes,
            "tags" => RefTreeSection.Tags,
            _ => null,
        };
        if (section is not { } known)
        {
            key = default;
            return false;
        }

        key = new SidebarFolderKey(known, value[(slash + 1)..]);
        return true;
    }

    public string Format() => Section switch
    {
        RefTreeSection.Heads => "heads/" + Path,
        RefTreeSection.Remotes => "remotes/" + Path,
        RefTreeSection.Tags => "tags/" + Path,
        _ => throw new ArgumentOutOfRangeException(nameof(Section), Section, "Unknown sidebar folder section."),
    };

    public override string ToString() => Format();
}
