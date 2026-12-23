using System.Text.RegularExpressions;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

public sealed class ViewModelDependencyTests
{
    // This list only gets shorter. Do not add a new file.
    private static readonly string[] FilesThatUseAvalonia =
    [
        "BlameViewModel.cs",
        "FontSafety.cs",
        "FontSelection.cs",
        "HistoryColumnWidths.cs",
        "MainWindowViewModel.cs",
        "RepoTabViewModel.Changes.cs",
        "RepoTabViewModel.FileHistory.cs",
        "RepoTabViewModel.Health.cs",
        "RepoTabViewModel.History.cs",
        "RepoTabViewModel.Remote.cs",
        "RepoTabViewModel.Rewrite.cs",
        "RepoTabViewModel.Search.cs",
        "RepoTabViewModel.Worktrees.cs",
        "RepoTabViewModel.cs",
        "TabProgress.cs",
        "UiErrors.cs",
    ];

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

        var added = users.Except(FilesThatUseAvalonia).Order(StringComparer.Ordinal).ToList();
        var stale = FilesThatUseAvalonia.Except(users).ToList();

        Assert.True(
            added.Count == 0,
            "A view model must not use Avalonia types. Move that code to Views. Files: " + string.Join(", ", added));
        Assert.True(
            stale.Count == 0,
            "Remove these entries from FilesThatUseAvalonia, the files no longer use Avalonia: " + string.Join(", ", stale));
    }
}
