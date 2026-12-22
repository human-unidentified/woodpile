namespace Woodpile.App.ViewModels;

public sealed class SettingsPreviewSession<T>
{
    private readonly Action<T> _apply;
    private readonly SettingsSaveGate _gate;
    private readonly Action _save;

    public SettingsPreviewSession(T snapshot, Action<T> apply, SettingsSaveGate gate, Action save)
    {
        Snapshot = snapshot;
        _apply = apply;
        _gate = gate;
        _save = save;
        _gate.Hold();
    }

    public T Snapshot { get; }

    public bool IsFinished { get; private set; }

    public void Change(T result)
    {
        if (!IsFinished)
        {
            _apply(result);
        }
    }

    public void Accept(T result)
    {
        if (IsFinished)
        {
            return;
        }

        _apply(result);
        IsFinished = true;
        _gate.Release(save: true, _save);
    }

    public void Cancel()
    {
        if (IsFinished)
        {
            return;
        }

        try
        {
            _apply(Snapshot);
        }
        finally
        {
            IsFinished = true;
            _gate.Release(save: false, _save);
        }
    }
}
