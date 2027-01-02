namespace Woodpile.Tests.Fixtures;

public sealed class IntegrationTraitTests
{
    private const string TraitText = "[Trait(\"Category\", \"Integration\")]";

    private static readonly string[] ProcessMarkers =
        ["new TempRepo", "GitRunner", "ProcessRunner", "GitLocator", "AppExecutableLocator", "HeadlessApp"];

    // These files name a marker type but never start a process.
    private static readonly string[] NoProcessFiles =
        ["Git/Running/GitLocatorTests.cs", "Git/Ops/Merge/ConflictMarkerTests.cs", "Git/Ops/Files/LastModifiedOpsTests.cs"];

    [Fact]
    public void FilesThatStartProcesses_HaveTheIntegrationTrait()
    {
        var missing = FindMissing("Woodpile.Tests").Concat(FindMissing("Woodpile.WindowTests")).ToList();

        Assert.True(
            missing.Count == 0,
            "Add [Trait(\"Category\", \"Integration\")] to the class in: " + string.Join(", ", missing));
    }

    private static List<string> FindMissing(string project)
    {
        var testsRoot = Path.Combine(RepositoryRoot.Locate(), "tests", project);
        var missing = new List<string>();
        foreach (var file in Directory.EnumerateFiles(testsRoot, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(testsRoot, file).Replace('\\', '/');
            if (relative.StartsWith("Fixtures/", StringComparison.Ordinal)
                || relative.StartsWith("bin/", StringComparison.Ordinal)
                || relative.StartsWith("obj/", StringComparison.Ordinal)
                || NoProcessFiles.Contains(relative))
            {
                continue;
            }

            var text = File.ReadAllText(file);
            if (!text.Contains("[Fact]", StringComparison.Ordinal) && !text.Contains("[Theory]", StringComparison.Ordinal))
            {
                continue;
            }

            if (ProcessMarkers.Any(marker => text.Contains(marker, StringComparison.Ordinal))
                && !text.Contains(TraitText, StringComparison.Ordinal))
            {
                missing.Add(relative);
            }
        }

        return missing;
    }
}
