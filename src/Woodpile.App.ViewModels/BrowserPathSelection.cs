namespace Woodpile.App.ViewModels;

/// <summary>The outcome of navigating a Browse files window to a path.</summary>
public enum BrowserPathSelection
{
    Superseded,
    Exact,
    Fallback,
    ReferenceChanged,
    Failed,
}
