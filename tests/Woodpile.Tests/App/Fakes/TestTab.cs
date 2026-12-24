using Woodpile.App.ViewModels;
using Woodpile.Git.Ops;
using Woodpile.Git.Search;
using Woodpile.Platform.Shell;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App.Fakes;

internal static class TestTab
{
    public static async Task<RepoTabViewModel> OpenAsync(TempRepo repo, InlineUiDispatcher ui)
    {
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        // The tests here build no path index, so the cache folder is never written.
        return new RepoTabViewModel(
            session,
            new PlatformShell(),
            ui,
            fileLog: null,
            cacheDirectory: Path.Combine(repo.RepoPath, ".git", "woodpile-cache"),
            new PathIndexBuildCoordinator(),
            new AutoFetchCoordinator(),
            new SemaphoreSlim(1, 1));
    }
}
