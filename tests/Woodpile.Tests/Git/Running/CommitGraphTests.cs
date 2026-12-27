using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Running;

[Trait("Category", "Integration")]
public sealed class CommitGraphTests
{
    [Fact]
    public void Exists_MainRepository_ReportsCommitGraphState()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");

        Assert.False(CommitGraph.Exists(repo.RepoPath));

        repo.Run("commit-graph", "write", "--reachable");

        Assert.True(CommitGraph.Exists(repo.RepoPath));
    }

    [Fact]
    public void Exists_LinkedWorktree_ResolvesCommitGraphFromCommonDir()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        repo.Run("commit-graph", "write", "--reachable");
        var worktreePath = Path.Combine(repo.RepoPath, ".worktrees", "feature");
        repo.Run("worktree", "add", "--quiet", "-b", "feature", worktreePath);

        Assert.True(CommitGraph.Exists(worktreePath));
    }

    [Fact]
    public void HasChangedPathFilters_NoGraph_IsFalse()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");

        Assert.False(CommitGraph.HasChangedPathFilters(repo.RepoPath));
    }

    [Fact]
    public void TryHasChangedPathFilters_NoGraph_IsKnownWithoutFilters()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");

        Assert.True(CommitGraph.TryHasChangedPathFilters(repo.RepoPath, out var hasFilters));
        Assert.False(hasFilters);
    }

    [Fact]
    public void TryHasChangedPathFilters_SingleFile_ReportsKnownState()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");

        repo.Run("commit-graph", "write", "--reachable");
        Assert.True(CommitGraph.TryHasChangedPathFilters(repo.RepoPath, out var withoutFilters));
        Assert.False(withoutFilters);

        repo.Run("commit-graph", "write", "--reachable", "--changed-paths");
        Assert.True(CommitGraph.TryHasChangedPathFilters(repo.RepoPath, out var withFilters));
        Assert.True(withFilters);
    }

    [Fact]
    public void TryHasChangedPathFilters_CorruptTruncatedOrMissing_IsUnknown()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        var infoDir = Path.Combine(repo.RepoPath, ".git", "objects", "info");
        Directory.CreateDirectory(infoDir);
        var graphFile = Path.Combine(infoDir, "commit-graph");

        File.WriteAllBytes(graphFile, [1, 2, 3]);
        Assert.False(CommitGraph.TryHasChangedPathFilters(repo.RepoPath, out _));

        File.Delete(graphFile);
        repo.Run("commit-graph", "write", "--reachable", "--changed-paths");
        var bytes = File.ReadAllBytes(graphFile);
        File.SetAttributes(graphFile, FileAttributes.Normal);
        File.WriteAllBytes(graphFile, bytes[..16]);
        Assert.False(CommitGraph.TryHasChangedPathFilters(repo.RepoPath, out _));
    }

    [Fact]
    public void TryHasChangedPathFilters_UnreadableGraphPath_IsUnknown()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        var infoDir = Path.Combine(repo.RepoPath, ".git", "objects", "info");
        Directory.CreateDirectory(infoDir);
        Directory.CreateDirectory(Path.Combine(infoDir, "commit-graph"));

        Assert.False(CommitGraph.TryHasChangedPathFilters(repo.RepoPath, out _));
    }

    [Fact]
    public void TryHasChangedPathFilters_MalformedTableAndMissingRequiredChunks_IsUnknown()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        var infoDir = Path.Combine(repo.RepoPath, ".git", "objects", "info");
        Directory.CreateDirectory(infoDir);
        var graphFile = Path.Combine(infoDir, "commit-graph");

        File.WriteAllBytes(
            graphFile,
            [
                (byte)'C', (byte)'G', (byte)'P', (byte)'H', 1, 1, 1, 0,
                (byte)'B', (byte)'I', (byte)'D', (byte)'X', 0, 0, 0, 0, 0, 0, 0, 32,
            ]);
        Assert.False(CommitGraph.TryHasChangedPathFilters(repo.RepoPath, out _));

        File.Delete(graphFile);
        repo.Run("commit-graph", "write", "--reachable", "--changed-paths");
        var valid = File.ReadAllBytes(graphFile);
        var chunkCount = valid[6];
        var terminator = 8 + chunkCount * 12;

        var missingTerminator = (byte[])valid.Clone();
        missingTerminator[terminator] = (byte)'X';
        File.SetAttributes(graphFile, FileAttributes.Normal);
        File.WriteAllBytes(graphFile, missingTerminator);
        Assert.False(CommitGraph.TryHasChangedPathFilters(repo.RepoPath, out _));

        var missingMandatory = (byte[])valid.Clone();
        var cdat = Encoding.ASCII.GetString(missingMandatory, 8, chunkCount * 12).IndexOf("CDAT", StringComparison.Ordinal);
        Assert.True(cdat >= 0);
        Encoding.ASCII.GetBytes("XXXX").CopyTo(missingMandatory, 8 + cdat);
        File.WriteAllBytes(graphFile, missingMandatory);
        Assert.False(CommitGraph.TryHasChangedPathFilters(repo.RepoPath, out _));
    }

    [Fact]
    public void TryHasChangedPathFilters_BrokenOrEmptyChain_IsUnknown()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        var graphsDir = Path.Combine(repo.RepoPath, ".git", "objects", "info", "commit-graphs");
        Directory.CreateDirectory(graphsDir);
        var chain = Path.Combine(graphsDir, "commit-graph-chain");

        File.WriteAllText(chain, string.Empty);
        Assert.False(CommitGraph.TryHasChangedPathFilters(repo.RepoPath, out _));

        File.WriteAllText(chain, "not-a-hash\n");
        Assert.False(CommitGraph.TryHasChangedPathFilters(repo.RepoPath, out _));

        File.WriteAllText(chain, new string('a', 40) + "\n");
        Assert.False(CommitGraph.TryHasChangedPathFilters(repo.RepoPath, out _));
    }

    [Fact]
    public void TryHasChangedPathFilters_TrailingHashMismatch_IsUnknown()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        repo.Run("commit-graph", "write", "--reachable", "--changed-paths");
        var graphFile = Path.Combine(repo.RepoPath, ".git", "objects", "info", "commit-graph");
        var valid = File.ReadAllBytes(graphFile);
        var corrupt = (byte[])valid.Clone();
        corrupt[^1] ^= 0xFF;

        WriteGraph(graphFile, corrupt);

        Assert.False(CommitGraph.TryHasChangedPathFilters(repo.RepoPath, out _));
        Assert.False(CommitGraph.HasChangedPathFilters(repo.RepoPath));
    }

    [Fact]
    public void TryHasChangedPathFilters_DataCorruptionWithValidStructure_IsUnknown()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        repo.Run("commit-graph", "write", "--reachable", "--changed-paths");
        var graphFile = Path.Combine(repo.RepoPath, ".git", "objects", "info", "commit-graph");
        var valid = File.ReadAllBytes(graphFile);

        foreach (var chunkId in new[] { "OIDL", "CDAT", "BIDX" })
        {
            var corrupt = (byte[])valid.Clone();
            var offset = ChunkOffset(corrupt, chunkId);
            corrupt[(int)offset] ^= 0xFF;

            WriteGraph(graphFile, corrupt);

            Assert.False(CommitGraph.TryHasChangedPathFilters(repo.RepoPath, out _));
        }
    }

    [Fact]
    public void TryHasChangedPathFilters_InvalidFanout_IsUnknown()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        repo.Run("commit-graph", "write", "--reachable");
        var graphFile = Path.Combine(repo.RepoPath, ".git", "objects", "info", "commit-graph");
        var valid = File.ReadAllBytes(graphFile);
        var fanoutOffset = (int)ChunkOffset(valid, "OIDF");

        var unordered = (byte[])valid.Clone();
        BinaryPrimitives.WriteUInt32BigEndian(unordered.AsSpan(fanoutOffset, 4), 2);
        Rehash(unordered);
        WriteGraph(graphFile, unordered);
        Assert.False(CommitGraph.TryHasChangedPathFilters(repo.RepoPath, out _));

        var inconsistent = (byte[])valid.Clone();
        BinaryPrimitives.WriteUInt32BigEndian(inconsistent.AsSpan(fanoutOffset + 255 * 4, 4), 2);
        Rehash(inconsistent);
        WriteGraph(graphFile, inconsistent);
        Assert.False(CommitGraph.TryHasChangedPathFilters(repo.RepoPath, out _));
    }

    [Fact]
    public void TryHasChangedPathFilters_CanceledToken_Throws()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        repo.Run("commit-graph", "write", "--reachable", "--changed-paths");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            CommitGraph.TryHasChangedPathFilters(repo.RepoPath, cancellation.Token, out _));
    }

    [Fact]
    public void HasChangedPathFilters_SingleFile_ReportsFilters()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");

        repo.Run("commit-graph", "write", "--reachable");
        Assert.True(CommitGraph.Exists(repo.RepoPath));
        Assert.False(CommitGraph.HasChangedPathFilters(repo.RepoPath));

        repo.Run("commit-graph", "write", "--reachable", "--changed-paths");
        Assert.True(CommitGraph.HasChangedPathFilters(repo.RepoPath));
    }

    [Fact]
    public void HasChangedPathFilters_Chain_ReportsFilters()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("First");
        repo.Run("commit-graph", "write", "--reachable", "--split");
        repo.WriteFile("file.txt", "two");
        repo.Commit("Second");
        repo.Run("commit-graph", "write", "--reachable", "--split=no-merge");
        var chain = Path.Combine(repo.RepoPath, ".git", "objects", "info", "commit-graphs", "commit-graph-chain");
        Assert.True(File.Exists(chain));
        Assert.True(File.ReadAllLines(chain).Length >= 2);
        Assert.False(CommitGraph.HasChangedPathFilters(repo.RepoPath));

        repo.Run("commit-graph", "write", "--reachable", "--changed-paths");
        Assert.True(CommitGraph.HasChangedPathFilters(repo.RepoPath));
        repo.WriteFile("file.txt", "three");
        repo.Commit("Third");
        repo.Run("commit-graph", "write", "--reachable", "--split=no-merge");
        Assert.True(File.ReadAllLines(chain).Length >= 2);

        Assert.True(CommitGraph.HasChangedPathFilters(repo.RepoPath));
    }

    [Fact]
    public void HasChangedPathFilters_CorruptFile_IsFalse()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        var infoDir = Path.Combine(repo.RepoPath, ".git", "objects", "info");
        File.WriteAllBytes(Path.Combine(infoDir, "commit-graph"), [1, 2, 3]);

        Assert.False(CommitGraph.HasChangedPathFilters(repo.RepoPath));
    }

    private static ulong ChunkOffset(byte[] graph, string chunkId)
    {
        var chunkCount = graph[6];
        for (var i = 0; i < chunkCount; i++)
        {
            var entry = 8 + i * 12;
            if (Encoding.ASCII.GetString(graph, entry, 4) == chunkId)
            {
                return BinaryPrimitives.ReadUInt64BigEndian(graph.AsSpan(entry + 4, 8));
            }
        }

        throw new InvalidOperationException($"Chunk {chunkId} was not found.");
    }

    private static void WriteGraph(string path, byte[] bytes)
    {
        File.SetAttributes(path, FileAttributes.Normal);
        File.WriteAllBytes(path, bytes);
    }

    private static void Rehash(byte[] graph)
    {
        var hashLength = graph[5] == 1 ? 20 : 32;
        var data = graph.AsSpan(0, graph.Length - hashLength);
        var hash = graph[5] == 1 ? SHA1.HashData(data) : SHA256.HashData(data);
        hash.CopyTo(graph.AsSpan(graph.Length - hashLength));
    }
}
