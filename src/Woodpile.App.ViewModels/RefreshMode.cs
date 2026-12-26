namespace Woodpile.App.ViewModels;

/// <summary>How fast a tab follows the changes of its repository. A smaller value is faster.</summary>
public enum RefreshMode
{
    AtOnce,

    /// <summary>The user sees the tab but works in another program, so there is a pause after each refresh.</summary>
    Slow,

    /// <summary>Nobody sees the tab, so the changes only wait.</summary>
    Paused,
}
