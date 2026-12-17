namespace Woodpile.Core.Git;

public interface IGitEnvironment
{
    bool IsWindows { get; }

    bool IsLinux { get; }

    bool IsMacOS { get; }

    string? GetEnvironmentVariable(string name);

    IReadOnlyList<string> GetPathDirectories();
}
