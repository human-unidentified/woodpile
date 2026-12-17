namespace Woodpile.Core.Infra;

public sealed class Settings
{
    public List<string> OpenRepositories { get; set; } = [];

    public string? ActiveRepository { get; set; }

    public List<string> RecentRepositories { get; set; } = [];

    public string Layout { get; set; } = "Bottom";

    public string SidebarMode { get; set; } = "Pinned";

    public string Theme { get; set; } = "System";

    public double SidebarWidth { get; set; } = 260;

    public double HistoryHeight { get; set; } = 220;

    public double FilesWidth { get; set; } = 320;

    public double RightDetailsWidth { get; set; } = 380;

    public double RightFilesHeight { get; set; } = 170;
}
