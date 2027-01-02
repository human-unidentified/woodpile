using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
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
        var diff = (await parser.ReadWorkingDiffAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken)).Single();
        Assert.Equal(3, diff.Hunks.Count);
        var patch = PatchBuilder.BuildHunk(diff, 0);
        await new IndexOps(repo.Runner).ApplyPatchToIndexAsync(repo.RepoPath, patch, cancellationToken: TestContext.Current.CancellationToken);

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
        var diff = (await parser.ReadWorkingDiffAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken)).Single();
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
        await new IndexOps(repo.Runner).ApplyPatchToIndexAsync(repo.RepoPath, patch, cancellationToken: TestContext.Current.CancellationToken);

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
        var diff = (await parser.ReadWorkingDiffAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken)).Single();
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
        await new IndexOps(repo.Runner).ApplyPatchToIndexAsync(repo.RepoPath, patch, cancellationToken: TestContext.Current.CancellationToken);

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
        var diff = (await parser.ReadWorkingDiffAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken)).Single();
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
        await new IndexOps(repo.Runner).ApplyPatchToIndexAsync(repo.RepoPath, patch, cancellationToken: TestContext.Current.CancellationToken);

        var cached = repo.Run("diff", "--cached").StandardOutput;
        Assert.Contains("+c", cached);
    }

    [Fact]
    public async Task CrlfFile_StageHunk_StagesOnlyThatHunk()
    {
        using var repo = new TempRepo();
        var baseText = string.Concat(Enumerable.Range(1, 30).Select(i => $"line {i}\r\n"));
        repo.WriteFile("file.txt", baseText);
        repo.Commit("Base");
        var modified = baseText
            .Replace("line 2\r\n", "changed one\r\n")
            .Replace("line 15\r\n", "changed two\r\n")
            .Replace("line 28\r\n", "changed three\r\n");
        repo.WriteFile("file.txt", modified);

        var parser = new DiffParser(repo.Runner);
        var diff = (await parser.ReadWorkingDiffAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken)).Single();
        Assert.Equal(3, diff.Hunks.Count);
        var patch = PatchBuilder.BuildHunk(diff, 0);
        await new IndexOps(repo.Runner).ApplyPatchToIndexAsync(repo.RepoPath, patch, cancellationToken: TestContext.Current.CancellationToken);

        var staged = repo.Run("show", ":file.txt").StandardOutput;
        Assert.Contains("changed one\r\n", staged);
        Assert.DoesNotContain("changed two", staged);
        Assert.DoesNotContain("changed three", staged);
        Assert.Contains("line 1\r\n", staged);
    }

    [Fact]
    public async Task CrlfFile_StageLine_StagesOnlySelectedLine()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "a\r\nb\r\n");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "a\r\nb\r\nnew1\r\nnew2\r\nnew3\r\n");

        var parser = new DiffParser(repo.Runner);
        var diff = (await parser.ReadWorkingDiffAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken)).Single();
        var hunk = diff.Hunks.Single();
        var selected = new HashSet<int>();
        for (var i = 0; i < hunk.Lines.Count; i++)
        {
            if (hunk.Lines[i].Kind == DiffLineKind.Added && hunk.Lines[i].Text == "new2\r")
            {
                selected.Add(i);
            }
        }

        Assert.Single(selected);
        var patch = PatchBuilder.Build(diff, 0, selected);
        await new IndexOps(repo.Runner).ApplyPatchToIndexAsync(repo.RepoPath, patch, cancellationToken: TestContext.Current.CancellationToken);

        var staged = repo.Run("show", ":file.txt").StandardOutput;
        Assert.Contains("new2\r\n", staged);
        Assert.DoesNotContain("new1", staged);
        Assert.DoesNotContain("new3", staged);
    }

    [Fact]
    public async Task SuppressBlankEmpty_StagesHunkWithBlankContextLine()
    {
        using var repo = new TempRepo();
        repo.Run("config", "--local", "diff.suppressBlankEmpty", "true");
        repo.WriteFile("file.txt", "a\n\nb\n");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "a\n\nb\nc\n");

        var parser = new DiffParser(repo.Runner);
        var diff = (await parser.ReadWorkingDiffAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken)).Single();
        var hunk = diff.Hunks.Single();
        Assert.Contains(hunk.Lines, line => line.Kind == DiffLineKind.Context && line.Text.Length == 0);
        var patch = PatchBuilder.BuildHunk(diff, 0);
        await new IndexOps(repo.Runner).ApplyPatchToIndexAsync(repo.RepoPath, patch, cancellationToken: TestContext.Current.CancellationToken);

        var staged = repo.Run("show", ":file.txt").StandardOutput;
        Assert.Equal("a\n\nb\nc\n", staged);
    }

    [Fact]
    public async Task NewFileInIndex_UnstageSelectedLine_KeepsOtherLinesStaged()
    {
        using var repo = new TempRepo();
        repo.WriteFile("base.txt", "base\n");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "keep1\npick\nkeep2\n");
        await new IndexOps(repo.Runner).StageAsync(repo.RepoPath, ["file.txt"], cancellationToken: TestContext.Current.CancellationToken);

        var parser = new DiffParser(repo.Runner);
        var diff = (await parser.ReadWorkingDiffAsync(repo.RepoPath, "file.txt", staged: true, cancellationToken: TestContext.Current.CancellationToken)).Single();
        Assert.True(diff.IsNewFile);
        var selected = SelectLine(diff.Hunks.Single(), DiffLineKind.Added, "pick");

        var patch = PatchBuilder.Build(diff, 0, selected, reverse: true);
        await new IndexOps(repo.Runner).ApplyPatchToIndexAsync(repo.RepoPath, patch, reverse: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.DoesNotContain("new file", patch);
        Assert.Equal("keep1\nkeep2\n", repo.Run("show", ":file.txt").StandardOutput);
        var cached = repo.Run("diff", "--cached").StandardOutput;
        Assert.Contains("+keep1", cached);
        Assert.Contains("+keep2", cached);
        Assert.DoesNotContain("+pick", cached);
        var unstaged = repo.Run("diff").StandardOutput;
        Assert.Contains("+pick", unstaged);
    }

    [Fact]
    public async Task DeletedFileInWorktree_StageSelectedLine_KeepsOtherLinesInIndex()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "keep1\npick\nkeep2\n");
        repo.Commit("Base");
        File.Delete(Path.Combine(repo.RepoPath, "file.txt"));

        var parser = new DiffParser(repo.Runner);
        var diff = (await parser.ReadWorkingDiffAsync(repo.RepoPath, "file.txt", cancellationToken: TestContext.Current.CancellationToken)).Single();
        Assert.True(diff.IsDeletedFile);
        var selected = SelectLine(diff.Hunks.Single(), DiffLineKind.Removed, "pick");

        var patch = PatchBuilder.Build(diff, 0, selected);
        await new IndexOps(repo.Runner).ApplyPatchToIndexAsync(repo.RepoPath, patch, cancellationToken: TestContext.Current.CancellationToken);

        Assert.DoesNotContain("deleted file", patch);
        Assert.Equal("keep1\nkeep2\n", repo.Run("show", ":file.txt").StandardOutput);
        var cached = repo.Run("diff", "--cached").StandardOutput;
        Assert.Contains("-pick", cached);
        Assert.DoesNotContain("-keep1", cached);
        Assert.DoesNotContain("-keep2", cached);
    }

    [Fact]
    public async Task DeletedFileInIndex_UnstageSelectedLine_RestoresOnlySelectedLine()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "keep1\npick\nkeep2\n");
        repo.Commit("Base");
        repo.Run("rm", "--quiet", "file.txt");

        var parser = new DiffParser(repo.Runner);
        var diff = (await parser.ReadWorkingDiffAsync(repo.RepoPath, "file.txt", staged: true, cancellationToken: TestContext.Current.CancellationToken)).Single();
        Assert.True(diff.IsDeletedFile);
        var selected = SelectLine(diff.Hunks.Single(), DiffLineKind.Removed, "pick");

        var patch = PatchBuilder.Build(diff, 0, selected, reverse: true);
        await new IndexOps(repo.Runner).ApplyPatchToIndexAsync(repo.RepoPath, patch, reverse: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("pick\n", repo.Run("show", ":file.txt").StandardOutput);
        var cached = repo.Run("diff", "--cached").StandardOutput;
        Assert.Contains("-keep1", cached);
        Assert.Contains("-keep2", cached);
        Assert.DoesNotContain("-pick", cached);
    }

    private static HashSet<int> SelectLine(DiffHunk hunk, DiffLineKind kind, string text)
    {
        var selected = new HashSet<int>();
        for (var i = 0; i < hunk.Lines.Count; i++)
        {
            if (hunk.Lines[i].Kind == kind && hunk.Lines[i].Text == text)
            {
                selected.Add(i);
            }
        }

        return selected;
    }
}
