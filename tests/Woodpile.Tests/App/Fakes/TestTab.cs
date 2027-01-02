using System.Diagnostics;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Git.Search;
using Woodpile.Platform.Shell;
using Woodpile.Tests.App.Highlighting;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App.Fakes;

internal static class TestTab
{
    public static async Task<RepoTabViewModel> OpenAsync(
        TempRepo repo,
        InlineUiDispatcher ui,
        SyntaxService? syntax = null,
        GitRunner? runner = null,
        IPlatformShell? shell = null,
        bool liveWatcher = false,
        string? path = null)
    {
        var session = await RepoSession.OpenAsync(runner ?? repo.Runner, path ?? repo.RepoPath);
        // The tests here build no path index, so the cache folder is never written.
        var tab = new RepoTabViewModel(
            session,
            shell ?? new PlatformShell(),
            ui,
            fileLog: null,
            cacheDirectory: Path.Combine(repo.RepoPath, ".git", "woodpile-cache"),
            new PathIndexBuildCoordinator(priorityClass: ProcessPriorityClass.Normal),
            new AutoFetchCoordinator(),
            new SemaphoreSlim(1, 1),
            syntax ?? new SyntaxService(ui, HighlightFixture.CreateLoader(_ => { }), _ => { }));
        // The inline dispatcher would run a refresh of the watcher beside the test.
        if (!liveWatcher)
        {
            tab.SetRefreshMode(RefreshMode.Paused);
        }

        return tab;
    }
}
