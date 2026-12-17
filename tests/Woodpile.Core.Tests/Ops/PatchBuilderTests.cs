using Woodpile.Core.Model;
using Woodpile.Core.Ops;
using Woodpile.Core.Parsing;
using Woodpile.Core.Tests.Fixtures;

namespace Woodpile.Core.Tests.Ops;

public sealed class PatchBuilderTests
{
    [Fact]
    public async Task OneHunkOfThree_StagesOnlyThatHunk()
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
        var diff = (await parser.ReadWorkingDiffAsync(repo.RepoPath)).Single();
        Assert.Equal(3, diff.Hunks.Count);
        var patch = PatchBuilder.BuildHunk(diff, 0);
        await new IndexOps(repo.Runner).ApplyPatchToIndexAsync(repo.RepoPath, patch);

        var cached = repo.Run("diff", "--cached").StandardOutput;
        Assert.Contains("changed one", cached);
        Assert.DoesNotContain("changed two", cached);
        Assert.DoesNotContain("changed three", cached);
    }

    [Fact]
    public async Task OneAddedLineOfFive_StagesOnlySelectedLine()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "a\nb\n");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "a\nb\nnew1\nnew2\nnew3\nnew4\nnew5\n");

        var parser = new DiffParser(repo.Runner);
        var diff = (await parser.ReadWorkingDiffAsync(repo.RepoPath)).Single();
        var hunk = diff.Hunks.Single();
        var selected = new HashSet<int>();
        for (var i = 0; i < hunk.Lines.Count; i++)
        {
            if (hunk.Lines[i].Kind == DiffLineKind.Added && hunk.Lines[i].Text == "new3")
            {
                selected.Add(i);
            }
        }

        var patch = PatchBuilder.Build(diff, 0, selected);
        await new IndexOps(repo.Runner).ApplyPatchToIndexAsync(repo.RepoPath, patch);

        var cached = repo.Run("diff", "--cached").StandardOutput;
        Assert.Contains("+new3", cached);
        Assert.DoesNotContain("new1", cached);
        Assert.DoesNotContain("new2", cached);
        Assert.DoesNotContain("new4", cached);
    }

    [Fact]
    public async Task OneRemovedLine_StagesOnlySelectedRemoval()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "a\nb\nc\nd\n");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "a\nd\n");

        var parser = new DiffParser(repo.Runner);
        var diff = (await parser.ReadWorkingDiffAsync(repo.RepoPath)).Single();
        var hunk = diff.Hunks.Single();
        var selected = new HashSet<int>();
        for (var i = 0; i < hunk.Lines.Count; i++)
        {
            if (hunk.Lines[i].Kind == DiffLineKind.Removed && hunk.Lines[i].Text == "c")
            {
                selected.Add(i);
            }
        }

        var patch = PatchBuilder.Build(diff, 0, selected);
        await new IndexOps(repo.Runner).ApplyPatchToIndexAsync(repo.RepoPath, patch);

        var cached = repo.Run("diff", "--cached").StandardOutput;
        Assert.Contains("-c", cached);
        Assert.DoesNotContain("-b", cached);
    }

    [Fact]
    public async Task FileWithoutNewlineAtEnd_StagesSelectedLine()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "a\nb\n");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "a\nb\nc");

        var parser = new DiffParser(repo.Runner);
        var diff = (await parser.ReadWorkingDiffAsync(repo.RepoPath)).Single();
        var hunk = diff.Hunks.Single();
        var selected = new HashSet<int>();
        for (var i = 0; i < hunk.Lines.Count; i++)
        {
            if (hunk.Lines[i].Kind == DiffLineKind.Added)
            {
                selected.Add(i);
            }
        }

        var patch = PatchBuilder.Build(diff, 0, selected);
        Assert.Contains("No newline at end of file", patch);
        await new IndexOps(repo.Runner).ApplyPatchToIndexAsync(repo.RepoPath, patch);

        var cached = repo.Run("diff", "--cached").StandardOutput;
        Assert.Contains("+c", cached);
    }
}
