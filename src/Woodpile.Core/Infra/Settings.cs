namespace Woodpile.Core.Infra;

public sealed class Settings
{
    public List<string> OpenRepositories { get; set; } = [];

    public string? ActiveRepository { get; set; }

    public List<string> RecentRepositories { get; set; } = [];

    public string Layout { get; set; } = "Bottom";

    public string SidebarMode { get; set; } = "Pinned";

    public string Theme { get; set; } = "System";
}
