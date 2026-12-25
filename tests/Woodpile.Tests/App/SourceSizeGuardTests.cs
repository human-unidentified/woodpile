using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

public sealed class SourceSizeGuardTests
{
    // Each limit is the current number of lines. Lower it when the files shrink.
    private const int MainWindowCodeLimit = 10019;
    private const int MainWindowMarkupLimit = 2501;
    private const int RepoTabViewModelLimit = 7352;

    [Fact]
    public void MainWindowCode_HasTheExpectedSize() =>
        AssertSize("Views", "MainWindow*.cs", MainWindowCodeLimit, nameof(MainWindowCodeLimit));

    [Fact]
    public void MainWindowMarkup_HasTheExpectedSize() =>
        AssertSize("Views", "MainWindow.axaml", MainWindowMarkupLimit, nameof(MainWindowMarkupLimit));

    [Fact]
    public void RepoTabViewModel_HasTheExpectedSize() =>
        AssertSize("ViewModels", "RepoTabViewModel*.cs", RepoTabViewModelLimit, nameof(RepoTabViewModelLimit));

    private static void AssertSize(string folder, string pattern, int limit, string limitName)
    {
        var root = Path.Combine(RepositoryRoot.Locate(), "src", "Woodpile.App", folder);
        var lines = Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories)
            .Sum(file => File.ReadLines(file).Count());

        Assert.True(
            lines <= limit,
            $"{pattern} has {lines} lines, the limit is {limit}. Move the new code to a separate class or control. " +
            $"If it must stay here, set {limitName} to {lines} and give the reason in the pull request.");
        Assert.True(
            lines >= limit,
            $"{pattern} has {lines} lines, the limit is {limit}. Set {limitName} to {lines}, so the files cannot grow back.");
    }
}
