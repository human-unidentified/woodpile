namespace Woodpile.App;

public enum StartMode
{
    Normal,

    /// <summary>The app started itself again after an error.</summary>
    Restarted,

    /// <summary>As Restarted, but the tabs of the last session stay closed.</summary>
    WithoutTabs,
}
