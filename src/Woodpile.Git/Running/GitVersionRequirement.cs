namespace Woodpile.Git.Running;

public static class GitVersionRequirement
{
    public const string MinimumVersionText = "2.32";

    public static readonly GitVersion MinimumVersion = new(2, 32, 0);

    public static bool IsSupported(string? versionText) =>
        GitVersion.TryParse(versionText, out var version) && IsSupported(version);

    public static bool IsSupported(GitVersion version) => version >= MinimumVersion;

    public static bool SupportsRebaseMergesSetting(GitVersion? version) => version is { } known && known >= new GitVersion(2, 41, 0);

    public static bool SupportsMergeTree(GitVersion? version) => version is { } known && known >= new GitVersion(2, 38, 0);

    public static bool SupportsLastModified(GitVersion? version) => version is { } known && known >= new GitVersion(2, 54, 0);

    public static string TooOldMessage(string version, string executablePath) =>
        $"Woodpile found Git {version} at {executablePath}. Woodpile needs Git {MinimumVersionText} or later. Update Git, then start Woodpile again.";

    public static string TooOldSettingsMessage(string version) =>
        $"Git {version} is too old. Woodpile needs {MinimumVersionText} or later.";
}
