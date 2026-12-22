namespace Woodpile.App.ViewModels;

public sealed class SettingsSaveGate
{
    public bool IsHeld { get; private set; }

    public void Hold() => IsHeld = true;

    public void Release(bool save, Action saveAction)
    {
        IsHeld = false;
        if (save)
        {
            saveAction();
        }
    }
}
