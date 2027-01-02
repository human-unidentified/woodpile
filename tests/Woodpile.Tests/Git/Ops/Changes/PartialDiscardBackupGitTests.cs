using System.Text;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class PartialDiscardBackupGitTests
{
    private const string Name = "file.txt";

    [Fact]
    public async Task DiscardHunk_BacksUpTheWholeFileBeforeThePatch()
    {
        using var repo = NewRepo();
        var baseText = string.Join('\n', Enumerable.Range(1, 40).Select(number => $"line {number}")) + "\n";
        var edited = baseText
            .Replace("line 2\n", "line 2 edited\n", StringComparison.Ordinal)
            .Replace("line 38\n", "line 38 edited\n", StringComparison.Ordinal);
        repo.WriteFile(Name, baseText);
        repo.Commit("base");
        repo.WriteFile(Name, edited);
        var file = await ReadDiffAsync(repo);
        Assert.Equal(2, file.Hunks.Count);

        var changed = await new PartialChangeOps(repo.Runner).DiscardAsync(repo.RepoPath, file, [PatchBuilder.WholeHunk(file, 0)], cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(changed);
        Assert.Equal(baseText.Replace("line 38\n", "line 38 edited\n", StringComparison.Ordinal), Read(repo));
        var backup = Assert.Single(await new RewriteOps(repo.Runner).ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Equal(BackupKind.Discard, backup.Kind);
        Assert.Equal([Name], TreePaths(repo, backup.RefName));
        Assert.Equal(edited, repo.Run("show", $"{backup.RefName}:{Name}").StandardOutput);
        AssertNoTempIndex(repo);
    }

    [Fact]
    public async Task DiscardSelectedLines_BacksUpTheWholeFileBeforeThePatch()
    {
        using var repo = NewRepo();
        repo.WriteFile(Name, "a\nb\nc\nd\ne\nf\n");
        repo.Commit("base");
        repo.WriteFile(Name, "A\nb\nc\nd\ne\nF\n");
        var file = await ReadDiffAsync(repo);
        var (lines, map) = DiffSelectionMap.Flatten(file);
        var selected = new List<int>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].Kind == DiffLineKind.Added && lines[i].Text.TrimEnd('\r') == "A")
            {
                selected.Add(i);
            }
            else if (lines[i].Kind == DiffLineKind.Removed && lines[i].Text.TrimEnd('\r') == "a")
            {
                selected.Add(i);
            }
        }

        Assert.Equal(2, selected.Count);
        var changed = await new PartialChangeOps(repo.Runner).DiscardAsync(repo.RepoPath, file, DiffSelectionMap.ToHunkGroups(map, selected, file), cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(changed);
        Assert.Equal("a\nb\nc\nd\ne\nF\n", Read(repo));
        var backup = Assert.Single(await new RewriteOps(repo.Runner).ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Equal([Name], TreePaths(repo, backup.RefName));
        Assert.Equal("A\nb\nc\nd\ne\nF\n", repo.Run("show", $"{backup.RefName}:{Name}").StandardOutput);
    }

    [Fact]
    public async Task Discard_WhenTheDiffIsStale_CreatesNoBackup()
    {
        using var repo = NewRepo();
        repo.WriteFile(Name, "a\n");
        repo.Commit("base");
        repo.WriteFile(Name, "edited\n");
        var file = await ReadDiffAsync(repo);
        repo.WriteFile(Name, "newer\n");

        var changed = await new PartialChangeOps(repo.Runner).DiscardAsync(repo.RepoPath, file, [PatchBuilder.WholeHunk(file, 0)], cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(changed);
        Assert.Equal("newer\n", Read(repo));
        Assert.Empty(await new RewriteOps(repo.Runner).ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        AssertNoTempIndex(repo);
    }

    [Fact]
    public async Task Discard_WhenBackupFails_StopsBeforeThePatch()
    {
        using var repo = NewRepo();
        repo.WriteFile(Name, "a\n");
        repo.Commit("base");
        repo.WriteFile(Name, "edited\n");
        var file = await ReadDiffAsync(repo);
        var backups = new RewriteOps(repo.Runner)
        {
            BeforeCreateDiscardBackupForTests = () => throw new IOException("Backup failed."),
        };

        var error = await Assert.ThrowsAsync<DiscardException>(() => new PartialChangeOps(repo.Runner, backups).DiscardAsync(repo.RepoPath, file, [PatchBuilder.WholeHunk(file, 0)], cancellationToken: TestContext.Current.CancellationToken));

        Assert.StartsWith($"Nothing was discarded. The edits in '{Name}' could not be backed up first.\nBackup failed.", error.Message);
        Assert.Equal("edited\n", Read(repo));
        Assert.Empty(Directory.EnumerateDirectories(Path.Combine(repo.RepoPath, ".git"), "woodpile-discard-*"));
        Assert.Empty(await backups.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        AssertNoTempIndex(repo);
    }

    [Fact]
    public async Task DiscardPartial_WithLossyFilter_BacksUpRawWorkingFile()
    {
        using var repo = new TempRepo();
        repo.Run("config", "core.autocrlf", "true");
        var stripspace = $"\"{repo.Runner.ExecutablePath.Replace('\\', '/')}\" stripspace";
        repo.Run("config", "filter.lossy.clean", stripspace);
        repo.Run("config", "filter.lossy.smudge", stripspace);
        repo.Run("config", "filter.lossy.required", "true");
        repo.WriteFile(".gitattributes", $"{Name} filter=lossy\n");
        repo.WriteFile(Name, "a\nb\nc\nd\ne\nf\ng\nh\ni\nj\n");
        repo.Commit("base");
        var raw = Encoding.UTF8.GetBytes("a\nB\nc\nd\ne\nf\ng\nh\ni\nj\n\n\n");
        File.WriteAllBytes(Path.Combine(repo.RepoPath, Name), raw);
        var file = await ReadDiffAsync(repo);

        var changed = await new PartialChangeOps(repo.Runner).DiscardAsync(repo.RepoPath, file, [PatchBuilder.WholeHunk(file, 0)], cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(changed);
        var backup = Assert.Single(await new RewriteOps(repo.Runner).ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        using var stream = new MemoryStream();
        await repo.Runner.RunToStreamAsync(repo.RepoPath, ["cat-file", "blob", $"{backup.RefName}:{Name}"], stream, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(raw, stream.ToArray());
    }

    private static TempRepo NewRepo()
    {
        var repo = new TempRepo();
        repo.Run("config", "core.autocrlf", "false");
        return repo;
    }

    private static string Read(TempRepo repo) => File.ReadAllText(Path.Combine(repo.RepoPath, Name));

    private static async Task<DiffFile> ReadDiffAsync(TempRepo repo) =>
        Assert.Single(await new DiffParser(repo.Runner).ReadWorkingDiffAsync(repo.RepoPath, Name, staged: false));

    private static IReadOnlyList<string> TreePaths(TempRepo repo, string revision)
    {
        var output = repo.Run("ls-tree", "-r", "-z", "--name-only", revision).StandardOutput;
        return output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    private static void AssertNoTempIndex(TempRepo repo) =>
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(repo.RepoPath, ".git"), "woodpile-backup-*"));
}
