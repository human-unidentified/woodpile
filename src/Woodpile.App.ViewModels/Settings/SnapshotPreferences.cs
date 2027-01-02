using Woodpile.Platform.Storage;

namespace Woodpile.App.ViewModels;

/// <param name="AutoMinutes">0 turns the automatic snapshots off.</param>
public sealed record SnapshotPreferences(int AutoMinutes, int KeepDays, int KeepCount, int MaxFileMegabytes)
{
    public const int MaxAutoMinutes = 1440;
    public const int MaxKeepDays = 365;
    public const int MaxKeepCount = 500;
    public const int MaxFileLimit = 100;

    public static SnapshotPreferences Default { get; } = From(new Settings.SnapshotSettings());

    public long MaxFileBytes => MaxFileMegabytes * 1024L * 1024L;

    public static SnapshotPreferences From(Settings.SnapshotSettings settings) =>
        new SnapshotPreferences(settings.AutoMinutes, settings.KeepDays, settings.KeepCount, settings.MaxFileMegabytes).Normalize();

    public SnapshotPreferences Normalize() => new(
        Math.Clamp(AutoMinutes, 0, MaxAutoMinutes),
        Math.Clamp(KeepDays, 1, MaxKeepDays),
        Math.Clamp(KeepCount, 1, MaxKeepCount),
        Math.Clamp(MaxFileMegabytes, 1, MaxFileLimit));

    public void WriteTo(Settings.SnapshotSettings settings)
    {
        settings.AutoMinutes = AutoMinutes;
        settings.KeepDays = KeepDays;
        settings.KeepCount = KeepCount;
        settings.MaxFileMegabytes = MaxFileMegabytes;
    }
}
