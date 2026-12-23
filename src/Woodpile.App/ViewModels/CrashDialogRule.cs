namespace Woodpile.App.ViewModels;

/// <summary>Says what the user can do after an unexpected error. Use it on the UI thread.</summary>
public sealed class CrashDialogRule(StartMode startMode)
{
    // An error in this time after a restart probably comes from the tabs that open again.
    private static readonly TimeSpan StartTime = TimeSpan.FromSeconds(30);

    private int _count;

    public void AddError() => _count++;

    public CrashDialogKind KindOf(TimeSpan sinceStart)
    {
        if (startMode == StartMode.Restarted && sinceStart < StartTime)
        {
            return CrashDialogKind.OpenWithoutTabsOrClose;
        }

        return _count <= 1 ? CrashDialogKind.RestartOrContinue : CrashDialogKind.RestartOrClose;
    }
}
