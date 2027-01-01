using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.App.Highlighting;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class BlameShowCommitGitTests
{
    [Fact]
    public async Task ShowCommit_TypedEventWins_AndHonorsUncommittedDisabledDisposed()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "alpha\n");
        repo.Commit("One");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var ui = new InlineUiDispatcher();
        var syntax = new SyntaxService(ui, HighlightFixture.CreateLoader(_ => { }), _ => { });
        var shaCalls = new List<string>();
        var blame = new BlameViewModel(session, ui, syntax, shaCalls.Add);
        var commit = CreateCommit(new string('a', 40));
        var typed = new List<BlameCommit>();
        blame.ShowCommitRequested += (_, value) => typed.Add(value);

        Assert.True(blame.ShowCommitEnabled);

        blame.ShowCommit(commit);

        Assert.Same(commit, Assert.Single(typed));
        Assert.Empty(shaCalls);

        blame.ShowCommit(commit with { Sha = new string('0', 40) });

        Assert.Single(typed);
        Assert.Empty(shaCalls);

        blame.ShowCommitEnabled = false;
        blame.ShowCommit(commit);

        Assert.Single(typed);
        Assert.Empty(shaCalls);

        blame.ShowCommitEnabled = true;
        blame.ShowCommit(commit.Sha);

        Assert.Equal([commit.Sha], shaCalls);

        blame.Dispose();
        blame.ShowCommit(commit);

        Assert.Single(typed);
        Assert.Equal([commit.Sha], shaCalls);
    }

    [Fact]
    public async Task ShowCommit_WithoutTypedSubscriber_UsesOldShaCallbackOnce_AndSkipsUncommitted()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "alpha\n");
        repo.Commit("One");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var ui = new InlineUiDispatcher();
        var syntax = new SyntaxService(ui, HighlightFixture.CreateLoader(_ => { }), _ => { });
        var shaCalls = new List<string>();
        using var blame = new BlameViewModel(session, ui, syntax, shaCalls.Add);
        var commit = CreateCommit(new string('b', 40));

        blame.ShowCommit(commit);

        Assert.Equal([commit.Sha], shaCalls);

        blame.ShowCommit(commit with { Sha = new string('0', 40) });

        Assert.Equal([commit.Sha], shaCalls);

        blame.ShowCommitEnabled = false;
        blame.ShowCommit(commit);

        Assert.Equal([commit.Sha], shaCalls);
    }

    private static BlameCommit CreateCommit(string sha) =>
        new(
            sha,
            "Author",
            "author@example.com",
            DateTimeOffset.UnixEpoch,
            "Summary",
            false,
            null,
            null,
            "a.txt");
}
