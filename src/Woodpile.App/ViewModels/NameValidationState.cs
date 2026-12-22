namespace Woodpile.App.ViewModels;

/// <summary>
/// Tracks the validity of a name that a dialog checks while the user types.
/// The accept button changes only when the final answer changes, not while a check runs.
/// </summary>
internal sealed class NameValidationState(Action<bool> applyEnabled)
{
    private bool? _enabled;

    public bool IsValid { get; private set; }

    public bool IsPending { get; private set; }

    public bool CanAccept => IsValid && !IsPending;

    public void BeginCheck() => IsPending = true;

    public void SetResult(bool valid)
    {
        IsPending = false;
        IsValid = valid;
        if (_enabled != (bool?)valid)
        {
            _enabled = valid;
            applyEnabled(valid);
        }
    }
}
