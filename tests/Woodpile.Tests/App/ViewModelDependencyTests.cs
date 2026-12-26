using System.Text.RegularExpressions;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

public sealed class ViewModelDependencyTests
{
    [Fact]
    public void ViewModels_DoNotUseAvalonia()
    {
        var root = Path.Combine(RepositoryRoot.Locate(), "src", "Woodpile.App", "ViewModels");
        var avalonia = new Regex(@"\bAvalonia\b");
        var users = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(file => File.ReadLines(file).Any(line =>
                !line.TrimStart().StartsWith("//", StringComparison.Ordinal) && avalonia.IsMatch(line)))
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
            .ToList();

        Assert.True(
            users.Count == 0,
            "A view model must not use Avalonia types. Move that code to Views. Files: " + string.Join(", ", users));
    }
}
