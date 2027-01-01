using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class DiffContextGitTests
{
    // Equal blocks in the middle and at the end: a patch without context lines also fits the last block.
    private const string Same = "same\nsame\nsame\n";
    private const string Gap = Same + "same\nsame\nsame\nsame\n";
    private const string Old = "value\nvalue\n";
    private const string New = "new\nnew\n";
    private const string Half = "value\nnew\n";
    private const string Base = Same + Old + Gap + Old;
    private const string Edited = Same + New + Gap + New;

    [Theory]
    [InlineData("0", null, false, Same + New + Gap + Old)]
    [InlineData("1", null, false, Same + New + Gap + Old)]
    [InlineData("0", null, true, Same + Half + Gap + Old)]
    [InlineData("1", null, true, Same + Half + Gap + Old)]
    [InlineData("0", "20", true, Same + Half + Gap + Old)]
    public async Task Stage_ChangesOnlyTheChosenPlace(string context, string? interHunk, bool lines, string expected)
    {
        using var repo = CreateRepo(context, interHunk);
        var shown = await ReadDiffAsync(repo, staged: false);

        var done = await new PartialChangeOps(repo.Runner).ApplyToIndexAsync(repo.RepoPath, shown, [Select(shown, lines)], unstage: false, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(done);
        Assert.Equal(expected, ReadIndex(repo));
        Assert.Equal(Edited, ReadFile(repo));
    }

    [Theory]
    [InlineData("0", null, false, Same + Old + Gap + New)]
    [InlineData("1", null, false, Same + Old + Gap + New)]
    [InlineData("0", null, true, Same + Half + Gap + New)]
    [InlineData("1", null, true, Same + Half + Gap + New)]
    [InlineData("0", "20", true, Same + Half + Gap + New)]
    public async Task Unstage_ChangesOnlyTheChosenPlace(string context, string? interHunk, bool lines, string expected)
    {
        using var repo = CreateRepo(context, interHunk);
        repo.Run("add", "file.txt");
        var shown = await ReadDiffAsync(repo, staged: true);

        var done = await new PartialChangeOps(repo.Runner).ApplyToIndexAsync(repo.RepoPath, shown, [Select(shown, lines)], unstage: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(done);
        Assert.Equal(expected, ReadIndex(repo));
        Assert.Equal(Edited, ReadFile(repo));
    }

    [Theory]
    [InlineData("0", null, false, Same + Old + Gap + New)]
    [InlineData("1", null, false, Same + Old + Gap + New)]
    [InlineData("0", null, true, Same + Half + Gap + New)]
    [InlineData("1", null, true, Same + Half + Gap + New)]
    [InlineData("0", "20", true, Same + Half + Gap + New)]
    public async Task Discard_ChangesOnlyTheChosenPlace(string context, string? interHunk, bool lines, string expected)
    {
        using var repo = CreateRepo(context, interHunk);
        var shown = await ReadDiffAsync(repo, staged: false);

        var done = await new PartialChangeOps(repo.Runner).DiscardAsync(repo.RepoPath, shown, [Select(shown, lines)], cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(done);
        Assert.Equal(expected, ReadFile(repo));
        Assert.Equal(Base, ReadIndex(repo));
    }

    // Git takes the context lines of a diff with "-w" from the new file.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SideBySide_WithHiddenWhitespace_ShowsTheOldTextOnTheLeft(bool commit)
    {
        using var repo = new TempRepo();
        repo.Run("config", "core.autocrlf", "false");
        repo.WriteFile("file.txt", "a\nb\nc\n");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "  a\nchanged\nc\n");
        var parser = new DiffParser(repo.Runner);

        IReadOnlyList<DiffFile> files;
        if (commit)
        {
            repo.Commit("Edit");
            using var budget = new PatchReadBudget(maxFileBytes: DiffParser.MaxFileDiffBytes);
            files = (await parser.ReadCommitDiffBoundedAsync(repo.RepoPath, "HEAD", budget, whitespace: DiffWhitespace.IgnoreAll, cancellationToken: TestContext.Current.CancellationToken)).Files;
        }
        else
        {
            files = await parser.ReadWorkingDiffAsync(repo.RepoPath, "file.txt", whitespace: DiffWhitespace.IgnoreAll, cancellationToken: TestContext.Current.CancellationToken);
        }

        var rows = SideBySideBuilder.Build(Assert.Single(Assert.Single(files).Hunks).Lines);

        Assert.Equal(["a", "b", "c"], rows.Skip(1).Select(row => row.Left!.Text));
        Assert.Equal(["  a", "changed", "c"], rows.Skip(1).Select(row => row.Right!.Text));
    }

    // "GIT_DIFF_OPTS=--unified=0" wins over the option of DiffArgs, so git must not get the value of the user.
    [Fact]
    public async Task GitCommands_GetNoDiffOptionsFromTheEnvironment()
    {
        using var repo = new TempRepo();

        var result = await repo.Runner.RunAsync(repo.RepoPath, ["-c", "alias.show-env=!printf '[%s]' \"${GIT_DIFF_OPTS-not set}\"", "show-env"], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("[]", result.StandardOutput);
    }

    private static TempRepo CreateRepo(string context, string? interHunk)
    {
        var repo = SharedStart.Create(nameof(DiffContextGitTests), start =>
        {
            start.Run("config", "core.autocrlf", "false");
            start.WriteFile("file.txt", Base);
            start.Commit("Base");
        });
        repo.Run("config", "diff.context", context);
        if (interHunk is not null)
        {
            repo.Run("config", "diff.interHunkContext", interHunk);
        }

        repo.WriteFile("file.txt", Edited);
        return repo;
    }

    // The whole first hunk, or its second removed and second added line.
    private static (int HunkIndex, IReadOnlySet<int> LineIndexes) Select(DiffFile diff, bool lines)
    {
        if (!lines)
        {
            return PatchBuilder.WholeHunk(diff, 0);
        }

        var changed = PatchBuilder.WholeHunk(diff, 0).LineIndexes.Order().ToList();
        var removed = changed.Where(index => diff.Hunks[0].Lines[index].Kind == DiffLineKind.Removed).ToList();
        var added = changed.Where(index => diff.Hunks[0].Lines[index].Kind == DiffLineKind.Added).ToList();
        return (0, new HashSet<int> { removed[1], added[1] });
    }

    private static async Task<DiffFile> ReadDiffAsync(TempRepo repo, bool staged) =>
        Assert.Single(await new DiffParser(repo.Runner).ReadWorkingDiffAsync(repo.RepoPath, "file.txt", staged));

    private static string ReadIndex(TempRepo repo) => repo.Run("show", ":file.txt").StandardOutput;

    private static string ReadFile(TempRepo repo) => File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt"));
}
