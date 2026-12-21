namespace Woodpile.Core.Tests.Fixtures;

internal static class RepositoryRoot
{
    public static string Locate()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Woodpile.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName
            ?? throw new InvalidOperationException("Could not find Woodpile.sln above the test output directory.");
    }
}
