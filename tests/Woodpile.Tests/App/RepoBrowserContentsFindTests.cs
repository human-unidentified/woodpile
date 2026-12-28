using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class RepoBrowserContentsFindTests
{
    [Fact]
    public async Task FindInContents_StepsThroughOneLineAndAcrossLinesWithWrap()
    {
        using var repo = new TempRepo();
        repo.WriteFile("notes.txt", "test test\nno\ntest\n");
        repo.Commit("First");
        await using var browser = await OpenAsync(repo);
        var model = browser.Model;
        await SelectAsync(model, "notes.txt");
        var targets = new List<RepoContentsScrollTarget>();
        model.ContentsScrollRequested += (_, target) => targets.Add(target);
        model.ContentsFindText = "test";

        model.FindInContents(forward: true);
        Assert.Equal("1 of 3", model.ContentsFindStatus);
        Assert.Equal(1, model.CurrentContentsLine);
        Assert.Equal("test test", model.CurrentContentsLineText);
        Assert.Equal((1, 0, 4), LastTarget(targets));

        model.FindInContents(forward: true);
        Assert.Equal("2 of 3", model.ContentsFindStatus);
        Assert.Equal(1, model.CurrentContentsLine);
        Assert.Equal((1, 5, 4), LastTarget(targets));

        model.FindInContents(forward: true);
        Assert.Equal("3 of 3", model.ContentsFindStatus);
        Assert.Equal(3, model.CurrentContentsLine);
        Assert.Equal("test", model.CurrentContentsLineText);
        Assert.Equal((3, 0, 4), LastTarget(targets));

        model.FindInContents(forward: true);
        Assert.Equal("1 of 3", model.ContentsFindStatus);
        Assert.Equal(1, model.CurrentContentsLine);
        Assert.Equal((1, 0, 4), LastTarget(targets));

        model.FindInContents(forward: false);
        Assert.Equal("3 of 3", model.ContentsFindStatus);
        Assert.Equal(3, model.CurrentContentsLine);
        Assert.Equal((3, 0, 4), LastTarget(targets));

        model.FindInContents(forward: false);
        Assert.Equal("2 of 3", model.ContentsFindStatus);
        Assert.Equal(1, model.CurrentContentsLine);
        Assert.Equal((1, 5, 4), LastTarget(targets));

        model.FindInContents(forward: false);
        Assert.Equal("1 of 3", model.ContentsFindStatus);
        Assert.Equal(1, model.CurrentContentsLine);
        Assert.Equal((1, 0, 4), LastTarget(targets));
    }

    [Fact]
    public async Task FindInContents_CountsOverlappingMatchesAndIgnoresCase()
    {
        using var repo = new TempRepo();
        repo.WriteFile("overlap.txt", "aaaa\nAaAa\n");
        repo.WriteFile("case.txt", "Test tEsT\n");
        repo.Commit("First");
        await using var browser = await OpenAsync(repo);
        var model = browser.Model;
        await SelectAsync(model, "overlap.txt");
        var targets = new List<RepoContentsScrollTarget>();
        model.ContentsScrollRequested += (_, target) => targets.Add(target);
        model.ContentsFindText = "aa";

        model.FindInContents(forward: true);
        Assert.Equal("1 of 6", model.ContentsFindStatus);
        Assert.Equal((1, 0, 2), LastTarget(targets));
        model.FindInContents(forward: true);
        Assert.Equal("2 of 6", model.ContentsFindStatus);
        Assert.Equal((1, 1, 2), LastTarget(targets));
        model.FindInContents(forward: true);
        Assert.Equal("3 of 6", model.ContentsFindStatus);
        Assert.Equal((1, 2, 2), LastTarget(targets));
        model.FindInContents(forward: true);
        Assert.Equal("4 of 6", model.ContentsFindStatus);
        Assert.Equal(2, model.CurrentContentsLine);
        Assert.Equal((2, 0, 2), LastTarget(targets));
        model.FindInContents(forward: true);
        Assert.Equal("5 of 6", model.ContentsFindStatus);
        Assert.Equal((2, 1, 2), LastTarget(targets));
        model.FindInContents(forward: true);
        Assert.Equal("6 of 6", model.ContentsFindStatus);
        Assert.Equal((2, 2, 2), LastTarget(targets));
        model.FindInContents(forward: true);
        Assert.Equal("1 of 6", model.ContentsFindStatus);
        Assert.Equal((1, 0, 2), LastTarget(targets));
        model.FindInContents(forward: false);
        Assert.Equal("6 of 6", model.ContentsFindStatus);
        Assert.Equal((2, 2, 2), LastTarget(targets));
        model.FindInContents(forward: false);
        Assert.Equal("5 of 6", model.ContentsFindStatus);
        Assert.Equal((2, 1, 2), LastTarget(targets));

        await SelectAsync(model, "case.txt");
        model.ContentsFindText = "TEST";
        model.FindInContents(forward: true);
        Assert.Equal("1 of 2", model.ContentsFindStatus);
        Assert.Equal((1, 0, 4), LastTarget(targets));
        model.FindInContents(forward: true);
        Assert.Equal("2 of 2", model.ContentsFindStatus);
        Assert.Equal((1, 5, 4), LastTarget(targets));
        model.FindInContents(forward: true);
        Assert.Equal("1 of 2", model.ContentsFindStatus);
        Assert.Equal((1, 0, 4), LastTarget(targets));
    }

    [Fact]
    public async Task FindInContents_NoMatchEmptySearchAndAfterFileSwitch()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "alpha\nbeta\n");
        repo.WriteFile("b.txt", "needle needle\n");
        repo.Commit("First");
        await using var browser = await OpenAsync(repo);
        var model = browser.Model;
        await SelectAsync(model, "a.txt");
        var targets = new List<RepoContentsScrollTarget>();
        model.ContentsScrollRequested += (_, target) => targets.Add(target);
        model.ContentsFindText = "missing";

        model.FindInContents(forward: true);

        Assert.Equal("No matches", model.ContentsFindStatus);
        Assert.Equal(0, model.CurrentContentsLine);
        Assert.Empty(targets);

        model.ContentsFindText = string.Empty;
        model.FindInContents(forward: true);
        Assert.Equal(string.Empty, model.ContentsFindStatus);

        await SelectAsync(model, "b.txt");
        Assert.Equal(string.Empty, model.ContentsFindText);
        Assert.Equal(string.Empty, model.ContentsFindStatus);
        var before = targets.Count;
        model.ContentsFindText = "needle";
        model.FindInContents(forward: true);
        Assert.Equal("1 of 2", model.ContentsFindStatus);
        Assert.Equal(1, model.CurrentContentsLine);
        Assert.Equal((1, 0, 6), LastTarget(targets));
        model.FindInContents(forward: true);
        Assert.Equal("2 of 2", model.ContentsFindStatus);
        Assert.Equal((1, 7, 6), LastTarget(targets));
        Assert.Equal(before + 2, targets.Count);
    }

    [Fact]
    public async Task FindButtons_StateFollowsQueryContentSearchResultsAndFileSwitch()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "needle needle\nother\n");
        repo.WriteFile("b.txt", "beta\n");
        repo.WriteFile("empty.txt", string.Empty);
        repo.Commit("First");
        await using var browser = await OpenAsync(repo);
        var model = browser.Model;
        var changed = new List<string>();
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(model.CanFindPreviousInContents) or nameof(model.CanFindNextInContents))
            {
                changed.Add(e.PropertyName);
            }
        };

        Assert.False(model.HasContentsLines);
        model.ContentsFindText = "needle";
        Assert.False(model.CanFindPreviousInContents);
        Assert.False(model.CanFindNextInContents);

        changed.Clear();
        await SelectAsync(model, "a.txt");
        Assert.Contains(nameof(model.CanFindPreviousInContents), changed);
        Assert.Contains(nameof(model.CanFindNextInContents), changed);
        Assert.False(model.CanFindPreviousInContents);
        Assert.False(model.CanFindNextInContents);

        changed.Clear();
        model.ContentsFindText = "needle";
        Assert.Contains(nameof(model.CanFindPreviousInContents), changed);
        Assert.Contains(nameof(model.CanFindNextInContents), changed);
        Assert.True(model.CanFindPreviousInContents);
        Assert.True(model.CanFindNextInContents);
        Assert.Equal(string.Empty, model.ContentsFindStatus);

        changed.Clear();
        model.FindInContents(forward: true);
        Assert.Equal("1 of 2", model.ContentsFindStatus);
        Assert.True(model.CanFindPreviousInContents);
        Assert.True(model.CanFindNextInContents);
        Assert.Contains(nameof(model.CanFindPreviousInContents), changed);
        Assert.Contains(nameof(model.CanFindNextInContents), changed);

        model.FindInContents(forward: false);
        Assert.Equal("2 of 2", model.ContentsFindStatus);
        Assert.True(model.CanFindPreviousInContents);
        Assert.True(model.CanFindNextInContents);

        changed.Clear();
        model.ContentsFindText = "absent";
        Assert.Contains(nameof(model.CanFindPreviousInContents), changed);
        Assert.Contains(nameof(model.CanFindNextInContents), changed);
        Assert.Equal(string.Empty, model.ContentsFindStatus);
        Assert.True(model.CanFindPreviousInContents);
        Assert.True(model.CanFindNextInContents);

        changed.Clear();
        model.FindInContents(forward: true);
        Assert.Equal("No matches", model.ContentsFindStatus);
        Assert.False(model.CanFindPreviousInContents);
        Assert.False(model.CanFindNextInContents);
        Assert.Contains(nameof(model.CanFindPreviousInContents), changed);
        Assert.Contains(nameof(model.CanFindNextInContents), changed);

        model.ContentsFindText = "beta";
        Assert.True(model.CanFindPreviousInContents);
        Assert.True(model.CanFindNextInContents);
        model.FindInContents(forward: true);
        Assert.Equal("No matches", model.ContentsFindStatus);
        Assert.False(model.CanFindPreviousInContents);
        Assert.False(model.CanFindNextInContents);

        model.ContentsFindText = "other";
        Assert.True(model.CanFindPreviousInContents);
        Assert.True(model.CanFindNextInContents);
        model.FindInContents(forward: true);
        Assert.Equal("1 of 1", model.ContentsFindStatus);
        Assert.True(model.CanFindPreviousInContents);
        Assert.True(model.CanFindNextInContents);

        model.ContentsFindText = string.Empty;
        Assert.False(model.CanFindPreviousInContents);
        Assert.False(model.CanFindNextInContents);
        model.FindInContents(forward: true);
        Assert.Equal(string.Empty, model.ContentsFindStatus);
        Assert.False(model.CanFindPreviousInContents);
        Assert.False(model.CanFindNextInContents);

        model.OpenContentsFind();
        model.ContentsFindText = "needle";
        Assert.True(model.CanFindPreviousInContents);
        Assert.True(model.CanFindNextInContents);
        changed.Clear();
        model.CloseContentsFind();
        Assert.Contains(nameof(model.CanFindPreviousInContents), changed);
        Assert.Contains(nameof(model.CanFindNextInContents), changed);
        changed.Clear();
        model.OpenContentsFind();
        Assert.Contains(nameof(model.CanFindPreviousInContents), changed);
        Assert.Contains(nameof(model.CanFindNextInContents), changed);

        changed.Clear();
        await SelectAsync(model, "b.txt");
        Assert.Contains(nameof(model.CanFindPreviousInContents), changed);
        Assert.Contains(nameof(model.CanFindNextInContents), changed);
        Assert.Equal(string.Empty, model.ContentsFindText);
        Assert.False(model.CanFindPreviousInContents);
        Assert.False(model.CanFindNextInContents);

        var empty = model.Rows.Cast<RepoTreeRow>().Single(row => row.Path == "empty.txt");
        model.SelectedRow = empty;
        await WaitUntilAsync(() => !model.IsContentsLoading && model.SelectedRow == empty && model.HasContentsMessage);
        Assert.False(model.HasContentsLines);
        model.ContentsFindText = "beta";
        Assert.False(model.CanFindPreviousInContents);
        Assert.False(model.CanFindNextInContents);
    }

    private static (int Line, int Column, int Length) LastTarget(List<RepoContentsScrollTarget> targets) =>
        targets.Count > 0 ? (targets[^1].Line, targets[^1].Column, targets[^1].Length) : (0, 0, 0);

    private static async Task SelectAsync(RepoBrowserViewModel model, string path)
    {
        var row = model.Rows.Cast<RepoTreeRow>().Single(entry => entry.Path == path);
        model.SelectedRow = row;
        await WaitUntilAsync(() => !model.IsContentsLoading && model.HasContentsLines);
    }

    private static async Task<Browser> OpenAsync(TempRepo repo)
    {
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var host = new Host();
        var model = new RepoBrowserViewModel(
            session, new RepoTreeCache(), host, "harbor", BrowserReference.FromInitialReference("main"));
        await model.InitializeAsync();
        await WaitUntilAsync(() => !model.IsContentsLoading);
        return new Browser(model, host);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        Assert.True(condition(), "The condition was not true before the timeout.");
    }

    private sealed class Host : IRepoBrowserHost
    {
        public event Action? RefsChanged;

        public event Action? Closed;

        public bool HasSubscribers => RefsChanged is not null || Closed is not null;
    }

    private sealed class Browser(RepoBrowserViewModel model, Host host) : IAsyncDisposable
    {
        public RepoBrowserViewModel Model { get; } = model;

        public Host Host { get; } = host;

        public ValueTask DisposeAsync()
        {
            Model.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
