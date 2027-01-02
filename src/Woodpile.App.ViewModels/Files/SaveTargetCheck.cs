namespace Woodpile.App.ViewModels;

/// <summary>The result of checking a Save as target path and its ancestors.</summary>
public sealed record SaveTargetCheck(
    bool IsValid,
    string? Reason,
    string? FullPath,
    bool Exists,
    SaveTargetIdentity? Identity)
{
    public static SaveTargetCheck Invalid(string reason) => new(false, reason, null, false, null);
}
