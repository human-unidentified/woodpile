using System.Diagnostics;

namespace Woodpile.Git.Running;

public sealed record GitOptions
{
    public static GitOptions Default { get; } = new();

    public bool BackgroundRead { get; init; }

    public bool ThrowOnError { get; init; } = true;

    public string? StandardInput { get; init; }

    public IReadOnlyDictionary<string, string>? AdditionalEnvironment { get; init; }

    public ProcessPriorityClass? PriorityClass { get; init; }

    /// <summary>Not set: background reads are killed on cancel, all other commands run to their end.</summary>
    public bool? KillOnCancel { get; init; }
}
