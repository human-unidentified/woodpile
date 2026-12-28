using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

public sealed class SourceSizeGuardTests
{
    // Each limit is the current number of lines. Lower it when the files shrink.
    private const int MainWindowCodeLimit = 9636;
    private const int MainWindowMarkupLimit = 2571;
    private const int RepoTabViewModelLimit = 8223;

    [Fact]
    public void MainWindowCode_HasTheExpectedSize() =>
        AssertSize("Woodpile.App/Views", "MainWindow*.cs", MainWindowCodeLimit, nameof(MainWindowCodeLimit));

    [Fact]
    public void MainWindowMarkup_HasTheExpectedSize() =>
        AssertSize("Woodpile.App/Views", "MainWindow.axaml", MainWindowMarkupLimit, nameof(MainWindowMarkupLimit));

    [Fact]
    public void RepoTabViewModel_HasTheExpectedSize() =>
        AssertSize("Woodpile.App.ViewModels", "RepoTabViewModel*.cs", RepoTabViewModelLimit, nameof(RepoTabViewModelLimit));

    private static void AssertSize(string folder, string pattern, int limit, string limitName)
    {
        var root = Path.Combine(RepositoryRoot.Locate(), "src", folder);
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
