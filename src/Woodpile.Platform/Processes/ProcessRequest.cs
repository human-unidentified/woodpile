using System.Diagnostics;

namespace Woodpile.Platform.Processes;

public sealed record ProcessRequest(
    string FileName,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory)
{
    public IReadOnlyDictionary<string, string>? Environment { get; init; }

    public string? StandardInput { get; init; }

    public ProcessPriorityClass? PriorityClass { get; init; }

    /// <summary>
    /// True: a cancelled token kills the process tree. False: the token is checked only before start,
    /// then the process runs to its end and RunAsync returns its real result. Only RunAsync reads this flag.
    /// </summary>
    public bool KillOnCancel { get; init; } = true;
}
