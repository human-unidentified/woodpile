using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App.Highlighting;

public sealed class HighlightingDependencyTests
{
    [Fact]
    public void TextMateSharp_IsUsedOnlyInItsFolder()
    {
        var root = Path.Combine(RepositoryRoot.Locate(), "src", "Woodpile.App");

        var users = Sources(root, "using TextMateSharp", "TextMateSharp.")
            .Where(file => !file.StartsWith("Highlighting/TextMate/", StringComparison.Ordinal));

        Assert.Empty(users);
    }

    [Fact]
    public void Highlighting_DoesNotUseAvalonia()
    {
        var root = Path.Combine(RepositoryRoot.Locate(), "src", "Woodpile.App", "Highlighting");

        Assert.Empty(Sources(root, "using Avalonia", "Avalonia."));
    }

    private static List<string> Sources(string root, params string[] marks) =>
        Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
            .Where(file => !file.StartsWith("bin/", StringComparison.Ordinal) && !file.StartsWith("obj/", StringComparison.Ordinal))
            .Where(file => File.ReadLines(Path.Combine(root, file)).Any(line => marks.Any(line.Contains)))
            .ToList();
}
