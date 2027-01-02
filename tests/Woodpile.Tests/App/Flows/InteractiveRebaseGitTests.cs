using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

/// <summary>Compares the history after a rebase with the list that the window showed.</summary>
[Trait("Category", "Integration")]
public sealed class InteractiveRebaseGitTests : IAsyncLifetime
{
    private readonly TempRepo _repo = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-rebase-").FullName;
    private readonly InlineUiDispatcher _ui = new();
    private MainWindowViewModel _main = null!;
    private RepoTabViewModel _tab = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _repo.WriteFile("base.txt", "base\n");
        _repo.Commit("Base");
        _main = TestMainViewModel.Create(new SettingsStore(Path.Combine(_folder, "settings.json")), _ui, new FakeDialogs());
        _tab = await TestTab.OpenAsync(_repo, _ui);
    }

    public ValueTask DisposeAsync()
    {
        _tab.Dispose();
        _repo.Dispose();
        TestDirectory.Delete(_folder);
        return ValueTask.CompletedTask;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task RandomEdits_MakeTheHistoryThatTheWindowShows(int seed)
    {
        string[] messages =
        [
            "One\n\nbody of one\n", "# Two\n\n#2 is not a comment\n", "Three\n\n\n\nfar body  \n", "fixup! One\n",
            "  Indented\n\n\ttab\n", "Шесть\n\n'quotes' \"x\" $(id) `id`\n", "", "drop 1234567\n\npick 7654321\n",
        ];
        for (var i = 0; i < messages.Length; i++)
        {
            CommitFile($"f{i}.txt", messages[i]);
        }

        var tree = Git("rev-parse", "HEAD^{tree}");
        using var viewModel = await OpenAsync();
        var random = new Random(seed);
        for (var i = 0; i < 25; i++)
        {
            Edit(viewModel, random, i);
        }

        if (!viewModel.CanApply)
        {
            viewModel.Undo();
        }

        Assert.True(viewModel.CanApply, viewModel.Error);
        var shown = ReadShown(viewModel);
        var result = await ApplyAsync(viewModel);

        Assert.False(result.HasConflicts);
        Assert.Equal(shown, ReadHistory());
        if (viewModel.DeletedCommits.Count == 0)
        {
            Assert.Equal(tree, Git("rev-parse", "HEAD^{tree}"));
        }
    }

    [Fact]
    public async Task TakeOut_CommitWithoutMessage_RemovesItsPartOfTheGroupMessage()
    {
        CommitFile("a.txt", "A\n");
        CommitFile("b.txt", "B\n");
        CommitFile("c.txt", "");
        using var viewModel = await OpenAsync();
        viewModel.Squash();
        viewModel.Squash();
        viewModel.SetExpanded(viewModel.Items[0], true);

        viewModel.SelectedItem = viewModel.Items.First(item => item.Member?.Subject == "A");
        viewModel.TakeOut();

        Assert.Equal("B", viewModel.Items[0].Row.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FirstCommitOfAGroupIsNotApplied_TheGroupStaysApart(bool skip)
    {
        WriteAndCommit("file.txt", "1\n", "Older");
        WriteAndCommit("file.txt", "2\n", "Deleted");
        WriteAndCommit("file.txt", "3\n", "Conflict");
        CommitFile("b.txt", "B\n");
        CommitFile("last.txt", "Last\n");
        using var viewModel = await OpenAsync();
        Select(viewModel, 1);
        viewModel.Squash();
        Select(viewModel, 2);
        viewModel.ToggleDeleted();
        var group = viewModel.Items[1].Row.Message;

        Assert.True((await ApplyAsync(viewModel)).HasConflicts);
        var ops = new MergeOps(_repo.Runner);
        if (skip)
        {
            await ops.SkipAsync(_repo.RepoPath, RepoState.Rebasing, cancellationToken: Token);
        }
        else
        {
            _repo.WriteFile("file.txt", "1\n");
            _repo.Run("add", "file.txt");
            await ops.ContinueAsync(_repo.RepoPath, RepoState.Rebasing, cancellationToken: Token);
        }

        Assert.Equal([new("Older", "file.txt"), new(group, "b.txt"), new("Last", "last.txt")], ReadHistory());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConflictInAGroupAndThenInTheNextCommit_KeepsBothMessages(bool skip)
    {
        WriteAndCommit("file.txt", "1\n", "One");
        WriteAndCommit("file.txt", "2\n", "Two");
        WriteAndCommit("file.txt", "3\n", "Three");
        using var viewModel = await OpenAsync();
        viewModel.Drop(viewModel.Items[0], new RebaseDrop(RebaseDropKind.Into, 2));
        var shown = ReadShown(viewModel);
        shown[0] = shown[0] with { Files = "file.txt" };

        Assert.True((await ApplyAsync(viewModel)).HasConflicts);
        var ops = new MergeOps(_repo.Runner);
        _repo.WriteFile("file.txt", "3\n");
        _repo.Run("add", "file.txt");
        // The next commit conflicts too. The step is done, so this is not an error.
        await ops.ContinueAsync(_repo.RepoPath, RepoState.Rebasing, cancellationToken: Token);
        Assert.NotEmpty(_repo.Run("ls-files", "--unmerged").StandardOutput);
        if (skip)
        {
            shown.RemoveAt(1);
            await ops.SkipAsync(_repo.RepoPath, RepoState.Rebasing, cancellationToken: Token);
        }
        else
        {
            _repo.WriteFile("file.txt", "2\n");
            _repo.Run("add", "file.txt");
            await ops.ContinueAsync(_repo.RepoPath, RepoState.Rebasing, cancellationToken: Token);
        }

        Assert.Equal(shown, ReadHistory());
    }

    [Fact]
    public async Task FirstCommitOfAGroupIsCommittedByHand_TheGroupStaysOneCommit()
    {
        WriteAndCommit("file.txt", "1\n", "Older");
        WriteAndCommit("file.txt", "2\n", "Deleted");
        WriteAndCommit("file.txt", "3\n", "Conflict");
        CommitFile("b.txt", "B\n");
        using var viewModel = await OpenAsync();
        viewModel.Squash();
        Select(viewModel, 1);
        viewModel.ToggleDeleted();
        var group = viewModel.Items[0].Row.Message;

        Assert.True((await ApplyAsync(viewModel)).HasConflicts);
        _repo.WriteFile("file.txt", "3\n");
        _repo.Run("commit", "-a", "-m", "By hand");
        await new MergeOps(_repo.Runner).ContinueAsync(_repo.RepoPath, RepoState.Rebasing, cancellationToken: Token);

        Assert.Equal([new("Older", "file.txt"), new(group, "b.txt file.txt")], ReadHistory());
    }

    private static void Edit(InteractiveRebaseViewModel viewModel, Random random, int step)
    {
        var item = viewModel.Items[random.Next(viewModel.Items.Count)];
        viewModel.SelectedItem = item;
        var rows = viewModel.Items[^1].RowIndex + 1;
        switch (random.Next(9))
        {
            case 0 or 1:
                viewModel.Drop(item, new RebaseDrop(RebaseDropKind.Into, random.Next(rows)));
                break;
            case 2 or 3:
                viewModel.Drop(item, new RebaseDrop(RebaseDropKind.Between, random.Next(rows + 1)));
                break;
            case 4:
                viewModel.TakeOut();
                break;
            case 5:
                viewModel.SetMessage($"New {step}\n\n# {step}\n");
                break;
            case 6:
                viewModel.ToggleDeleted();
                break;
            case 7:
                viewModel.Undo();
                break;
            case 8:
                viewModel.Squash();
                break;
        }
    }

    private async Task<InteractiveRebaseViewModel> OpenAsync() =>
        _main.CreateInteractiveRebaseViewModel(
            _tab, await new RebaseRangeReader(_repo.Runner).ReadDownToAsync(_repo.RepoPath, Git("rev-list", "--reverse", "HEAD").Split('\n')[1].Trim(), Token));

    private Task<RewriteOperationResult> ApplyAsync(InteractiveRebaseViewModel viewModel) =>
        new RebasePlanOps(_repo.Runner).RunAsync(_repo.RepoPath, viewModel.Plan, AppExecutableLocator.Locate(), cancellationToken: Token);

    private static void Select(InteractiveRebaseViewModel viewModel, int row) =>
        viewModel.SelectedItem = viewModel.Items.First(item => item.RowIndex == row);

    private void CommitFile(string file, string message) => WriteAndCommit(file, file + "\n", message);

    private void WriteAndCommit(string file, string text, string message)
    {
        _repo.WriteFile(file, text);
        _repo.Run("add", "--", file);
        var path = Path.Combine(_folder, "message.txt");
        File.WriteAllText(path, message);
        _repo.Run("commit", "--allow-empty-message", "--cleanup=verbatim", "-F", path);
    }

    private string Git(params string[] arguments) => _repo.Run(arguments).StandardOutput.Trim();

    private List<ShownCommit> ReadShown(InteractiveRebaseViewModel viewModel) =>
        viewModel.Items.Where(item => !item.IsMember && !item.IsDeleted).Reverse()
            .Select(item => new ShownCommit(
                Clean(item.Row.Message),
                string.Join(' ', item.Row.Commits.Select(commit => Git("show", "--format=", "--name-only", commit.Sha)).Order(StringComparer.Ordinal))))
            .ToList();

    private List<ShownCommit> ReadHistory() =>
        Git("rev-list", "--reverse", "HEAD").Split('\n').Skip(1).Select(sha => sha.Trim())
            .Select(sha => new ShownCommit(
                Clean(_repo.Run("log", "-1", "--format=%B", sha).StandardOutput),
                string.Join(' ', Git("show", "--format=", "--name-only", sha).Split('\n').Select(name => name.Trim()).Order(StringComparer.Ordinal))))
            .ToList();

    // A new message loses the spaces at the ends of its lines and extra empty lines.
    private static string Clean(string message) =>
        string.Join('\n', message.ReplaceLineEndings("\n").Trim('\n').Split('\n').Select(line => line.TrimEnd())
            .Aggregate(new List<string>(), (lines, line) =>
            {
                if (line.Length > 0 || lines is [.., { Length: > 0 }])
                {
                    lines.Add(line);
                }

                return lines;
            })).TrimEnd();

    private sealed record ShownCommit(string Message, string Files);
}
