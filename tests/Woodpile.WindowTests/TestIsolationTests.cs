using Woodpile.Platform.Storage;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class TestIsolationTests(HeadlessApp app)
{
    [Fact]
    public async Task TheApp_WritesItsProfileOnlyToTheTestOutput_AndLeavesTheRepository()
    {
        using var repo = HistoryRepo.Create(3);
        await app.RunAsync(driver => driver.OpenAsync(repo, commits: 3));

        var paths = AppPaths.ForCurrentProcess();
        Assert.All(
            [paths.SettingsPath, paths.LogsDirectory, paths.CacheDirectory],
            path => Assert.StartsWith(AppContext.BaseDirectory, path));
        Assert.Contains(Path.GetFileName(repo.RepoPath), File.ReadAllText(paths.SettingsPath));
        Assert.NotEmpty(Directory.EnumerateFiles(paths.LogsDirectory));

        repo.Dispose();
        Assert.False(Directory.Exists(repo.RepoPath), "Something still holds the repository folder.");
    }
}
