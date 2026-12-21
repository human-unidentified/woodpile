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
}
