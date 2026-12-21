namespace Woodpile.Platform.Shell;

public interface IEnvironment
{
    bool IsWindows { get; }

    bool IsLinux { get; }

    bool IsMacOS { get; }

    string? GetEnvironmentVariable(string name);

    IReadOnlyList<string> GetPathDirectories();
}
