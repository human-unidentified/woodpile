namespace Woodpile.Core.Tests.Fixtures;

internal static class AppExecutableLocator
{
    public static string Locate()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Woodpile.sln")))
        {
            directory = directory.Parent;
        }

        if (directory is null)
        {
            throw new InvalidOperationException("Could not find Woodpile.sln above the test output directory.");
        }

        var configuration = AppContext.BaseDirectory.Contains(
            $"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorChar}",
            StringComparison.OrdinalIgnoreCase)
            ? "Release"
            : "Debug";
        var fileName = OperatingSystem.IsWindows() ? "Woodpile.exe" : "Woodpile";
        var publishCandidate = Path.Combine(directory.FullName, "publish", fileName);
        var buildCandidate = Path.Combine(
            directory.FullName,
            "src",
            "Woodpile.App",
            "bin",
            configuration,
            "net10.0",
            fileName);
        if (string.Equals(configuration, "Release", StringComparison.OrdinalIgnoreCase)
            && File.Exists(publishCandidate))
        {
            return publishCandidate;
        }

        if (File.Exists(buildCandidate))
        {
            return buildCandidate;
        }

        if (File.Exists(publishCandidate))
        {
            return publishCandidate;
        }

        throw new FileNotFoundException(
            $"Woodpile app executable was not found at '{publishCandidate}' or '{buildCandidate}'. Publish or build the app before running tests.",
            buildCandidate);
    }
}
