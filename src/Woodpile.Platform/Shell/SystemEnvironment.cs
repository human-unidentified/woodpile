namespace Woodpile.Platform.Shell;

public sealed class SystemEnvironment : IEnvironment
{
    public bool IsWindows => OperatingSystem.IsWindows();

    public bool IsLinux => OperatingSystem.IsLinux();

    public bool IsMacOS => OperatingSystem.IsMacOS();

    public string? GetEnvironmentVariable(string name) => Environment.GetEnvironmentVariable(name);

    public IReadOnlyList<string> GetPathDirectories()
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        return string.IsNullOrEmpty(path)
            ? []
            : path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
    }
}
