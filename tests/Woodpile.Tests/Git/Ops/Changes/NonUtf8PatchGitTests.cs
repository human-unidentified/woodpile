using System.Text;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class NonUtf8PatchGitTests
{
    // "Privet" in Cyrillic, encoded as cp1251. These bytes are not valid UTF-8.
    private static readonly byte[] Cp1251Word = [0xCF, 0xF0, 0xE8, 0xE2, 0xE5, 0xF2];

    public enum PatchAction
    {
        StageLines,
        StageHunk,
        StageHunks,
        UnstageLines,
        UnstageHunk,
        UnstageHunks,
        DiscardLines,
        DiscardHunk,
        DiscardHunks,
    }

    [Theory]
    [InlineData(PatchAction.StageLines)]
    [InlineData(PatchAction.StageHunk)]
    [InlineData(PatchAction.StageHunks)]
    [InlineData(PatchAction.UnstageLines)]
    [InlineData(PatchAction.UnstageHunk)]
    [InlineData(PatchAction.UnstageHunks)]
    [InlineData(PatchAction.DiscardLines)]
    [InlineData(PatchAction.DiscardHunk)]
    [InlineData(PatchAction.DiscardHunks)]
    public async Task NonUtf8File_PatchActionChangesNothing(PatchAction action)
    {
        using var repo = new TempRepo();
        var path = Path.Combine(repo.RepoPath, "file.txt");
        var staged = action is PatchAction.UnstageLines or PatchAction.UnstageHunk or PatchAction.UnstageHunks;
        var stage = action is PatchAction.StageLines or PatchAction.StageHunk or PatchAction.StageHunks;
        // git apply accepts the corrupted patch only when the cp1251 bytes are on the side that it writes.
        File.WriteAllBytes(path, Lines(Cp1251Word, "two", stage ? "five" : Cp1251Word));
        repo.Commit("Base");
        File.WriteAllBytes(path, stage ? Lines(Cp1251Word, "TWO", "FIVE", Cp1251Word) : Lines(Cp1251Word, "TWO", "FIVE"));
        if (staged)
        {
            repo.Run("add", "file.txt");
        }

        var worktreeBefore = File.ReadAllBytes(path);
        var indexBefore = await IndexBytesAsync(repo, "file.txt");
        var diff = await ReadDiffAsync(repo, "file.txt", staged);

        var exception = await Record.ExceptionAsync(() => ApplyAsync(repo, diff, action));

        Assert.Equal(worktreeBefore, File.ReadAllBytes(path));
        Assert.Equal(indexBefore, await IndexBytesAsync(repo, "file.txt"));
        Assert.IsType<InvalidOperationException>(exception);
    }

    [Fact]
    public async Task NonUtf8RenamedFile_UnstageLineChangesNothing()
    {
        using var repo = new TempRepo();
        File.WriteAllBytes(Path.Combine(repo.RepoPath, "old.txt"), Lines(Cp1251Word, "two", Cp1251Word));
        repo.Commit("Base");
        repo.Run("mv", "old.txt", "new.txt");
        var path = Path.Combine(repo.RepoPath, "new.txt");
        File.WriteAllBytes(path, Lines(Cp1251Word, "two", "FIVE"));
        repo.Run("add", "new.txt");
        var indexBefore = await IndexBytesAsync(repo, "new.txt");
        var diff = await ReadDiffAsync(repo, "new.txt", staged: true, oldPath: "old.txt");
        Assert.True(diff.IsRenamed);

        var exception = await Record.ExceptionAsync(() => ApplyAsync(repo, diff, PatchAction.UnstageLines));

        Assert.Equal(indexBefore, await IndexBytesAsync(repo, "new.txt"));
        Assert.IsType<InvalidOperationException>(exception);
    }

    [Fact]
    public async Task Utf8CyrillicFile_StagesSelectedHunk()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "\u041F\u0440\u0438\u0432\u0435\u0442\n");
        repo.Commit("Base");
        const string changed = "\u041F\u0440\u0438\u0432\u0435\u0442\n\u041C\u0438\u0440\n";
        repo.WriteFile("file.txt", changed);
        var diff = await ReadDiffAsync(repo, "file.txt", staged: false);

        await ApplyAsync(repo, diff, PatchAction.StageLines);

        Assert.Equal(Encoding.UTF8.GetBytes(changed), await IndexBytesAsync(repo, "file.txt"));
    }

    private static byte[] Lines(params object[] lines)
    {
        var bytes = new List<byte>();
        foreach (var line in lines)
        {
            bytes.AddRange(line as byte[] ?? Encoding.ASCII.GetBytes((string)line));
            bytes.Add((byte)'\n');
            // Keeps the changes far enough apart to make two hunks.
            if (line is "two" or "TWO")
            {
                bytes.AddRange(Encoding.ASCII.GetBytes("a\nb\nc\nd\ne\nf\ng\nh\n"));
            }
        }

        return bytes.ToArray();
    }

    private static async Task<DiffFile> ReadDiffAsync(TempRepo repo, string path, bool staged, string? oldPath = null) =>
        Assert.Single(await new DiffParser(repo.Runner).ReadWorkingDiffAsync(repo.RepoPath, path, staged, oldPath));

    private static async Task<byte[]> IndexBytesAsync(TempRepo repo, string path)
    {
        using var stream = new MemoryStream();
        await repo.Runner.RunToStreamAsync(repo.RepoPath, ["cat-file", "blob", ":" + path], stream);
        return stream.ToArray();
    }

    // Takes the last hunk, because its lines can be ASCII while the file is not UTF-8.
    private static async Task ApplyAsync(TempRepo repo, DiffFile diff, PatchAction action)
    {
        var last = diff.Hunks.Count - 1;
        var reverse = action is PatchAction.UnstageLines or PatchAction.UnstageHunk or PatchAction.UnstageHunks;
        var discard = action is PatchAction.DiscardLines or PatchAction.DiscardHunk or PatchAction.DiscardHunks;
        var patch = action switch
        {
            PatchAction.StageHunk or PatchAction.UnstageHunk or PatchAction.DiscardHunk =>
                PatchBuilder.BuildHunk(diff, last, reverse),
            PatchAction.StageHunks or PatchAction.UnstageHunks or PatchAction.DiscardHunks =>
                PatchBuilder.Build(diff, [.. Enumerable.Range(0, diff.Hunks.Count).Select(i => (i, Changed(diff, i)))], reverse || discard),
            _ => PatchBuilder.Build(diff, last, Changed(diff, last), reverse || discard),
        };

        var index = new IndexOps(repo.Runner);
        if (discard)
        {
            await index.ApplyPatchToWorktreeAsync(repo.RepoPath, patch, reverse: true);
        }
        else
        {
            await index.ApplyPatchToIndexAsync(repo.RepoPath, patch, reverse);
        }
    }

    private static IReadOnlySet<int> Changed(DiffFile diff, int hunkIndex) =>
        diff.Hunks[hunkIndex].Lines
            .Select((line, i) => (line, i))
            .Where(pair => pair.line.Kind is DiffLineKind.Added or DiffLineKind.Removed)
            .Select(pair => pair.i)
            .ToHashSet();
}
