using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.App.Highlighting;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class CommitWindowViewModelGitTests
{
    [Fact]
    public Task Load_ShowsMessageFilesAndDiff() => UiThread.Run(async () =>
    {
        using var repo = CreateRepo();
        using var setup = await Setup.OpenAsync(repo);

        await setup.LoadAsync();

        var details = setup.Model.Details;
        Assert.Equal("Change the note", details.CommitSubject);
        Assert.Equal("Body of the change.", details.CommitBody.Trim());
        Assert.Equal("note.txt", Assert.Single(details.CommitFiles).Path);
        Assert.Contains(details.DiffLines!, line => line.Text.Contains("two", StringComparison.Ordinal));
        Assert.StartsWith($"{setup.Model.Commit.ShortSha} Change the note (", setup.Model.Title, StringComparison.Ordinal);
    });

    [Fact]
    public Task Load_DoesNotChangeTheSelectionOfTheTab() => UiThread.Run(async () =>
    {
        using var repo = CreateRepo();
        using var setup = await Setup.OpenAsync(repo, commitIndex: 1);
        var selected = setup.Tab.CommitDetails.SelectedCommit;

        await setup.LoadAsync();

        Assert.Same(selected, setup.Tab.CommitDetails.SelectedCommit);
        Assert.NotEqual(selected!.Sha, setup.Model.Commit.Sha);
    });

    [Fact]
    public Task NewBranchOnTheCommit_AppearsInLabels() => UiThread.Run(async () =>
    {
        using var repo = CreateRepo();
        using var setup = await Setup.OpenAsync(repo);
        repo.Branch("added-later");

        await setup.Tab.LoadHistoryAsync();

        await WaitForAsync(() => setup.Model.Labels.Any(label => label.Text == "added-later"));
    });

    [Fact]
    public Task AmendOfTheCommit_KeepsTheContentAndRemovesTheLabels() => UiThread.Run(async () =>
    {
        using var repo = CreateRepo();
        using var setup = await Setup.OpenAsync(repo);
        await setup.LoadAsync();
        var lines = setup.Model.Details.DiffLines;
        Assert.NotEmpty(setup.Model.Labels);
        repo.Run("commit", "--amend", "-m", "Rewritten");

        await setup.Tab.LoadHistoryAsync();

        await WaitForAsync(() => setup.Model.Labels.Count == 0);
        Assert.Equal("Change the note", setup.Model.Details.CommitSubject);
        Assert.Same(lines, setup.Model.Details.DiffLines);
    });

    [Fact]
    public Task WhitespaceOption_ReloadsTheDiff() => UiThread.Run(async () =>
    {
        using var repo = CreateRepo();
        using var setup = await Setup.OpenAsync(repo);
        await setup.LoadAsync();
        var lines = setup.Model.Details.DiffLines;

        setup.Diff.IgnoreWhitespaceChanges = true;

        await WaitForAsync(() => setup.Model.Details.DiffLines is { Count: > 0 } next && !ReferenceEquals(next, lines));
    });

    [Fact]
    public Task FilesAsTree_ChangesTheRows() => UiThread.Run(async () =>
    {
        using var repo = CreateRepo();
        repo.WriteFile(Path.Combine("folder", "inner.txt"), "inner\n");
        repo.Commit("Add a folder");
        using var setup = await Setup.OpenAsync(repo);
        setup.Tab.FilesAsTree = true;
        await setup.LoadAsync();
        Assert.Contains(setup.Model.Details.CommitFileRows!.Cast<ITreeRow>(), row => row is FileFolderRow);

        setup.Tab.FilesAsTree = false;

        Assert.DoesNotContain(setup.Model.Details.CommitFileRows!.Cast<ITreeRow>(), row => row is FileFolderRow);
    });

    [Fact]
    public Task TabClosed_RequestsClose() => UiThread.Run(async () =>
    {
        using var repo = CreateRepo();
        using var setup = await Setup.OpenAsync(repo);
        var requests = 0;
        setup.Model.CloseRequested += () => requests++;

        setup.Tab.Dispose();

        Assert.Equal(1, requests);
    });

    [Fact]
    public Task Dispose_RemovesSubscriptions() => UiThread.Run(async () =>
    {
        using var repo = CreateRepo();
        using var setup = await Setup.OpenAsync(repo);
        await setup.LoadAsync();
        var lines = setup.Model.Details.DiffLines;
        var labels = setup.Model.Labels;
        var requests = 0;
        setup.Model.CloseRequested += () => requests++;

        setup.Model.Dispose();
        setup.Model.Dispose();
        setup.Diff.IgnoreWhitespaceChanges = true;
        repo.Branch("added-later");
        await setup.Tab.LoadHistoryAsync();
        setup.Tab.Dispose();

        Assert.Same(lines, setup.Model.Details.DiffLines);
        Assert.Same(labels, setup.Model.Labels);
        Assert.Equal(0, requests);
    });

    private static TempRepo CreateRepo()
    {
        var repo = new TempRepo();
        repo.WriteFile("note.txt", "one\n");
        repo.Commit("Base");
        repo.WriteFile("note.txt", "two\n");
        repo.Commit("Change the note\n\nBody of the change.");
        return repo;
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), "The condition did not become true.");
            await Task.Delay(5);
        }
    }

    private sealed class Setup : IDisposable
    {
        private Setup(RepoTabViewModel tab, CommitWindowViewModel model, DiffDisplayViewModel diff)
        {
            Tab = tab;
            Model = model;
            Diff = diff;
        }

        public RepoTabViewModel Tab { get; }

        public CommitWindowViewModel Model { get; }

        public DiffDisplayViewModel Diff { get; }

        public static async Task<Setup> OpenAsync(TempRepo repo, int commitIndex = 0)
        {
            var ui = new InlineUiDispatcher { UiContext = SynchronizationContext.Current };
            var syntax = new SyntaxService(ui, HighlightFixture.CreateLoader(_ => { }), _ => { });
            var tab = await TestTab.OpenAsync(repo, ui, syntax);
            await tab.LoadHistoryAsync();
            await WaitForAsync(() => tab.HistoryItems is { Count: > 0 } && tab.CommitDetails.SelectedCommit is not null);
            var diff = new DiffDisplayViewModel();
            var commit = (HistoryRow)tab.HistoryItems![commitIndex]!;
            return new Setup(tab, new CommitWindowViewModel(tab, commit, diff, syntax, ui, null), diff);
        }

        public async Task LoadAsync()
        {
            await Model.LoadAsync();
            await WaitForAsync(() => Model.Details.DiffLines is { Count: > 0 } && !Model.Details.IsCommitFilesStale);
        }

        public void Dispose()
        {
            Model.Dispose();
            Tab.Dispose();
        }
    }
}
