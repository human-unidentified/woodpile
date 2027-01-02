using Woodpile.Platform.Storage;

namespace Woodpile.App.ViewModels;

public static class PullBehaviorText
{
    public static PullBehavior Parse(string? value)
    {
        if (string.Equals(value, "merge", StringComparison.OrdinalIgnoreCase))
        {
            return PullBehavior.Merge;
        }

        return string.Equals(value, "rebase", StringComparison.OrdinalIgnoreCase)
            ? PullBehavior.Rebase
            : PullBehavior.Default;
    }

    public static string ToSetting(PullBehavior behavior) => behavior switch
    {
        PullBehavior.Merge => "merge",
        PullBehavior.Rebase => "rebase",
        _ => Settings.RepositorySettings.DefaultPullBehavior,
    };
}
