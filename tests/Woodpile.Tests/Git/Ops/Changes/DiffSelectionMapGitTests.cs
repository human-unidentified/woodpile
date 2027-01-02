using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class DiffSelectionMapGitTests
{
    [Fact]
    public async Task SelectedAddedLinesInFirstAndThirdHunk_StagesOnlyThoseLines()
    {
        using var repo = new TempRepo();
        var baseText = string.Join('\n', Enumerable.Range(1, 30).Select(i => $"line {i}")) + "\n";
        repo.WriteFile("file.txt", baseText);
        repo.Commit("Base");
        var lines = baseText.Split('\n').ToList();
        lines[1] = "changed one";
        lines[14] = "changed two";
        lines[27] = "changed three";
        repo.WriteFile("file.txt", string.Join('\n', lines));

        var parser = new DiffParser(repo.Runner);
        var diff = (await parser.ReadWorkingDiffAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken)).Single();
        Assert.Equal(3, diff.Hunks.Count);
        var (flatLines, map) = DiffSelectionMap.Flatten(diff);
        var selected = new List<int>();
        for (var i = 0; i < flatLines.Count; i++)
        {
            var line = flatLines[i];
            if (line.Kind == DiffLineKind.Added
                && line.Text is "changed one" or "changed three")
            {
                selected.Add(i);
            }
        }

        var groups = DiffSelectionMap.ToHunkGroups(map, selected, diff);
        Assert.Equal(2, groups.Count);
        Assert.Equal(2, groups[0].HunkIndex);
        Assert.Equal(0, groups[1].HunkIndex);

        var index = new IndexOps(repo.Runner);
        foreach (var group in groups)
        {
            var patch = PatchBuilder.Build(diff, group.HunkIndex, group.LineIndexes);
            await index.ApplyPatchToIndexAsync(repo.RepoPath, patch, cancellationToken: TestContext.Current.CancellationToken);
        }

        var cached = repo.Run("diff", "--cached").StandardOutput;
        Assert.Contains("+changed one", cached);
        Assert.Contains("+changed three", cached);
        Assert.DoesNotContain("changed two", cached);
        Assert.DoesNotContain("+line 2", cached);
    }

    [Fact]
    public async Task DiscardSelectedAddedLineOfReplacement_LeavesOtherChanges()
    {
        using var repo = new TempRepo();
        var baseText = string.Join('\n', Enumerable.Range(1, 30).Select(i => $"line {i}")) + "\n";
        repo.WriteFile("file.txt", baseText);
        repo.Commit("Base");
        var lines = baseText.Split('\n').ToList();
        lines[1] = "changed one";
        lines[14] = "changed two";
        repo.WriteFile("file.txt", string.Join('\n', lines));

        var parser = new DiffParser(repo.Runner);
        var diff = (await parser.ReadWorkingDiffAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken)).Single();
        var (flatLines, map) = DiffSelectionMap.Flatten(diff);
        var selected = new List<int>();
        for (var i = 0; i < flatLines.Count; i++)
        {
            if (flatLines[i].Kind == DiffLineKind.Added && flatLines[i].Text == "changed two")
            {
                selected.Add(i);
            }
        }

        var groups = DiffSelectionMap.ToHunkGroups(map, selected, diff);
        var index = new IndexOps(repo.Runner);
        foreach (var group in groups)
        {
            var patch = PatchBuilder.Build(diff, group.HunkIndex, group.LineIndexes, reverse: true);
            await index.ApplyPatchToWorktreeAsync(repo.RepoPath, patch, reverse: true, cancellationToken: TestContext.Current.CancellationToken);
        }

        var content = File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt"));
        Assert.Contains("changed one", content);
        Assert.DoesNotContain("changed two", content);
        var unstaged = repo.Run("diff").StandardOutput;
        Assert.Contains("-line 15", unstaged);
        Assert.DoesNotContain("+changed two", unstaged);
    }
}
