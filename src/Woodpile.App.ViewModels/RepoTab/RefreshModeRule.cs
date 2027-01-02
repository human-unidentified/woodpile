namespace Woodpile.App.ViewModels;

public static class RefreshModeRule
{
    public static RefreshMode For(bool isActiveTab, bool isInBackground, bool isMinimized)
    {
        if (!isInBackground)
        {
            return RefreshMode.AtOnce;
        }

        return isActiveTab && !isMinimized ? RefreshMode.Slow : RefreshMode.Paused;
    }
}
