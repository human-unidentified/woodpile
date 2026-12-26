using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App.Highlighting;

public sealed class HighlightingDependencyTests
{
    [Fact]
    public void TextMateSharp_IsUsedOnlyInItsFolder()
    {
        var root = Path.Combine(RepositoryRoot.Locate(), "src");

        var users = Sources(root, "using TextMateSharp", "TextMateSharp.")
            .Where(file => !file.StartsWith("Woodpile.App.ViewModels/Highlighting/TextMate/", StringComparison.Ordinal));

        Assert.Empty(users);
    }

    private static List<string> Sources(string root, params string[] marks) =>
        Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
            .Where(file => !file.Contains("/bin/", StringComparison.Ordinal) && !file.Contains("/obj/", StringComparison.Ordinal))
            .Where(file => File.ReadLines(Path.Combine(root, file)).Any(line => marks.Any(line.Contains)))
            .ToList();
}
