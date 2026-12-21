namespace Woodpile.Core.Tests.Fixtures;

internal static class AppExecutableLocator
{
    public static string Locate()
    {
        var root = RepositoryRoot.Locate();
        var configuration = AppContext.BaseDirectory.Contains(
            $"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorChar}",
            StringComparison.OrdinalIgnoreCase)
            ? "Release"
            : "Debug";
        var fileName = OperatingSystem.IsWindows() ? "Woodpile.exe" : "Woodpile";
        var publishCandidate = Path.Combine(root, "publish", fileName);
        var buildCandidate = Path.Combine(
            root,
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
