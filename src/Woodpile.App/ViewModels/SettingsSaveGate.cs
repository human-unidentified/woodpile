namespace Woodpile.App.ViewModels;

public sealed class SettingsSaveGate
{
    private bool _skipped;

    public bool IsHeld { get; private set; }

    public void Hold()
    {
        IsHeld = true;
        _skipped = false;
    }

    public bool TrySkip()
    {
        if (!IsHeld)
        {
            return false;
        }

        _skipped = true;
        return true;
    }

    public void Release(bool save, Action saveAction)
    {
        var run = save || _skipped;
        IsHeld = false;
        _skipped = false;
        if (run)
        {
            saveAction();
        }
    }
}
