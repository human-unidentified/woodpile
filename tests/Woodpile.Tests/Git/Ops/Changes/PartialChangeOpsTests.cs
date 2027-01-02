using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class PartialChangeOpsTests
{
    // Two equal blocks, so a patch for one block also fits the other one.
    private const string Block = "a\nb\nc\nvalue\nd\ne\nf\n";
    private const string Edited = "a\nb\nc\nVALUE\nd\ne\nf\n";
    private const string Gap = "1\n2\n3\n4\n5\n6\n7\n8\n9\n";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Discard_EditMovedToAnEqualBlock_KeepsTheFile(bool wholeHunk)
    {
        using var repo = CreateRepo(Wrap(Block + Gap + Block));
        repo.WriteFile("file.txt", Wrap(Edited + Gap + Block));
        var shown = await ReadDiffAsync(repo);
        repo.WriteFile("file.txt", Wrap(Block + Gap + Edited));
        var before = ReadBytes(repo);

        var done = await DiscardAsync(repo, shown, wholeHunk ? PatchBuilder.WholeHunk(shown, 0) : RemovedAndAdded(shown));

        Assert.Equal(before, ReadBytes(repo));
        Assert.False(done);
    }

    [Fact]
    public async Task Discard_NewHunkBeforeTheConfirmedOne_KeepsTheFile()
    {
        using var repo = CreateRepo(Wrap(Block + Gap + Block));
        repo.WriteFile("file.txt", Wrap(Block + Gap + Edited));
        var shown = await ReadDiffAsync(repo);
        repo.WriteFile("file.txt", Wrap(Edited + Gap + Edited));
        var before = ReadBytes(repo);

        var done = await DiscardAsync(repo, shown, PatchBuilder.WholeHunk(shown, 0));

        Assert.Equal(before, ReadBytes(repo));
        Assert.False(done);
    }

    [Fact]
    public async Task Discard_FileRestoredMeanwhile_ReturnsFalse()
    {
        using var repo = CreateRepo(Wrap(Block));
        repo.WriteFile("file.txt", Wrap(Edited));
        var shown = await ReadDiffAsync(repo);
        repo.WriteFile("file.txt", Wrap(Block));

        var done = await DiscardAsync(repo, shown, PatchBuilder.WholeHunk(shown, 0));

        Assert.False(done);
        Assert.Equal(Wrap(Block), File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
    }

    [Fact]
    public async Task Discard_UnchangedFile_DiscardsOnlyTheHunk()
    {
        using var repo = CreateRepo(Wrap(Block + Gap + Block));
        repo.WriteFile("file.txt", Wrap(Edited + Gap + Edited));
        var shown = await ReadDiffAsync(repo);

        var done = await DiscardAsync(repo, shown, PatchBuilder.WholeHunk(shown, 1));

        Assert.True(done);
        Assert.Equal(Wrap(Edited + Gap + Block), File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ApplyToIndex_IndexChangedMeanwhile_KeepsTheIndex(bool unstage)
    {
        using var repo = CreateRepo(Wrap(Block + Gap + Block));
        repo.WriteFile("file.txt", Wrap(Edited + Gap + Block));
        if (unstage)
        {
            repo.Run("add", "file.txt");
        }

        var shown = await ReadDiffAsync(repo, staged: unstage);
        repo.WriteFile("file.txt", Wrap(Block + Gap + Edited));
        repo.Run("add", "file.txt");
        var before = repo.Run("ls-files", "-s").StandardOutput;

        var done = await new PartialChangeOps(repo.Runner).ApplyToIndexAsync(repo.RepoPath, shown, [PatchBuilder.WholeHunk(shown, 0)], unstage, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(done);
        Assert.Equal(before, repo.Run("ls-files", "-s").StandardOutput);
    }

    [Fact]
    public async Task ApplyToIndex_StagedRename_UnstagesTheHunk()
    {
        using var repo = CreateRepo(Wrap(Block + Gap + Block));
        repo.Run("mv", "file.txt", "new.txt");
        repo.WriteFile("new.txt", Wrap(Edited + Gap + Block));
        repo.Run("add", "new.txt");
        var shown = Assert.Single(
            await new DiffParser(repo.Runner).ReadWorkingDiffAsync(repo.RepoPath, "new.txt", staged: true, "file.txt", cancellationToken: TestContext.Current.CancellationToken));

        var done = await new PartialChangeOps(repo.Runner).ApplyToIndexAsync(repo.RepoPath, shown, [PatchBuilder.WholeHunk(shown, 0)], unstage: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(done);
        Assert.Equal(Wrap(Block + Gap + Block), repo.Run("show", ":new.txt").StandardOutput);
    }

    [Theory]
    [InlineData("stage", false)]
    [InlineData("stage", true)]
    [InlineData("unstage", false)]
    [InlineData("unstage", true)]
    [InlineData("discard", false)]
    [InlineData("discard", true)]
    public async Task AutoCrlf_KeepsLineEndings(string action, bool lines)
    {
        const string name = "мой файл.txt";
        using var repo = new TempRepo();
        repo.Run("config", "core.autocrlf", "true");
        var text = string.Concat(Enumerable.Range(1, 30).Select(number => $"line {number}\r\n"));
        repo.WriteFile(name, text);
        repo.Commit("Base");
        repo.WriteFile(name, text
            .Replace("line 3\r\n", "THREE\r\nextra\r\n", StringComparison.Ordinal)
            .Replace("line 25\r\n", "TWENTYFIVE\r\n", StringComparison.Ordinal));
        if (action == "unstage")
        {
            repo.Run("add", "-A");
        }

        var path = Path.Combine(repo.RepoPath, name);
        var before = File.ReadAllBytes(path);
        var shown = Assert.Single(await new DiffParser(repo.Runner).ReadWorkingDiffAsync(
            repo.RepoPath, name, staged: action == "unstage", cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(2, shown.Hunks.Count);
        var group = lines
            ? (0, shown.Hunks[0].Lines
                .Select((line, index) => (line, index))
                .Where(pair => pair.line.Text is "line 3" or "THREE")
                .Select(pair => pair.index)
                .ToHashSet())
            : PatchBuilder.WholeHunk(shown, 0);

        var ops = new PartialChangeOps(repo.Runner);
        var done = action == "discard"
            ? await ops.DiscardAsync(repo.RepoPath, shown, [group], cancellationToken: TestContext.Current.CancellationToken)
            : await ops.ApplyToIndexAsync(repo.RepoPath, shown, [group], unstage: action == "unstage", cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(done);
        var index = repo.Run("show", $":{name}").StandardOutput;
        var disk = File.ReadAllText(path);
        Assert.DoesNotContain("\r", index, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", disk.Replace("\r\n", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("TWENTYFIVE\r\n", disk, StringComparison.Ordinal);
        if (action != "discard")
        {
            Assert.Equal(before, File.ReadAllBytes(path));
        }

        var changed = action == "discard" ? disk : index;
        var hasThree = action == "stage";
        var hasExtra = action == "stage" ? !lines : lines;
        Assert.Equal(hasThree, changed.Contains("THREE", StringComparison.Ordinal));
        Assert.Equal(hasExtra, changed.Contains("extra", StringComparison.Ordinal));
    }

    private static string Wrap(string content) => Gap + content + Gap;

    private static TempRepo CreateRepo(string content) =>
        SharedStart.Create($"{nameof(PartialChangeOpsTests)} {content}", repo =>
        {
            repo.Run("config", "core.autocrlf", "false");
            repo.WriteFile("file.txt", content);
            repo.Commit("Base");
        });

    private static byte[] ReadBytes(TempRepo repo) => File.ReadAllBytes(Path.Combine(repo.RepoPath, "file.txt"));

    private static async Task<DiffFile> ReadDiffAsync(TempRepo repo, bool staged = false) =>
        Assert.Single(await new DiffParser(repo.Runner).ReadWorkingDiffAsync(repo.RepoPath, "file.txt", staged));

    private static (int HunkIndex, IReadOnlySet<int> LineIndexes) RemovedAndAdded(DiffFile diff) =>
        (0, diff.Hunks[0].Lines
            .Select((line, index) => (line, index))
            .Where(pair => pair.line.Text is "value" or "VALUE")
            .Select(pair => pair.index)
            .ToHashSet());

    private static Task<bool> DiscardAsync(TempRepo repo, DiffFile shown, (int, IReadOnlySet<int>) group) =>
        new PartialChangeOps(repo.Runner).DiscardAsync(repo.RepoPath, shown, [group]);
}
