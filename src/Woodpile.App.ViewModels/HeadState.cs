namespace Woodpile.App.ViewModels;

/// <summary>The checked-out branch, or a detached HEAD when <see cref="Branch"/> is null.</summary>
public readonly record struct HeadState(string? Branch)
{
    public static HeadState Detached { get; } = new(null);

    public bool IsDetached => Branch is null;

    public string DisplayName => Branch ?? "detached HEAD";
}
