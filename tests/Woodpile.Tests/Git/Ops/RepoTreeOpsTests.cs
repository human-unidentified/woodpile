using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RepoTreeOpsTests
{
    [Fact]
    public async Task ResolveCommitAsync_BranchAndTag_ReturnCommitSha()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "a\n");
        repo.Commit("First");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("tag", "-a", "v1", "-m", "annotated");
        var ops = new RepoTreeOps(repo.Runner);

        Assert.Equal(head, await ops.ResolveCommitAsync(repo.RepoPath, "main"));
        Assert.Equal(head, await ops.ResolveCommitAsync(repo.RepoPath, "v1"));
        Assert.Equal(head, await ops.ResolveCommitAsync(repo.RepoPath, head));
    }

    [Fact]
    public async Task ResolveCommitAsync_UnknownRef_ThrowsGitExceptionWithGitMessage()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "a\n");
        repo.Commit("First");
        var ops = new RepoTreeOps(repo.Runner);

        var exception = await Assert.ThrowsAsync<GitException>(
            () => ops.ResolveCommitAsync(repo.RepoPath, "no-such-ref"));

        Assert.Contains("Needed a single revision", exception.Message);
    }

    [Fact]
    public async Task ResolveCommitAsync_RefThatLooksLikeOption_IsNotTakenAsOption()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "a\n");
        repo.Commit("First");
        var ops = new RepoTreeOps(repo.Runner);

        await Assert.ThrowsAsync<GitException>(() => ops.ResolveCommitAsync(repo.RepoPath, "--all"));
    }

    [Fact]
    public async Task ResolveCommitAsync_EmptyRepository_ThrowsGitException()
    {
        using var repo = new TempRepo();
        var ops = new RepoTreeOps(repo.Runner);

        await Assert.ThrowsAsync<GitException>(() => ops.ResolveCommitAsync(repo.RepoPath, "HEAD"));
    }

    [Fact]
    public async Task ListAsync_RootAndFolder_ReturnChildrenWithSizes()
    {
        using var repo = new TempRepo();
        repo.WriteFile("root.txt", "12345");
        repo.WriteFile("мой каталог/файл с пробелом.txt", "abc");
        repo.WriteFile("a/b/c/d/deep.txt", "deep\n");
        repo.Commit("First");
        var ops = new RepoTreeOps(repo.Runner);
        var commit = await ops.ResolveCommitAsync(repo.RepoPath, "HEAD");

        var root = await ops.ListAsync(repo.RepoPath, commit);

        Assert.Equal(["a", "root.txt", "мой каталог"], root.Select(e => e.Name).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(5, root.Single(e => e.Name == "root.txt").Size);
        var folder = root.Single(e => e.Name == "мой каталог");
        Assert.Equal(TreeEntryKind.Tree, folder.Kind);
        var children = await ops.ListAsync(repo.RepoPath, folder.Oid);
        var child = Assert.Single(children);
        Assert.Equal("файл с пробелом.txt", child.Name);
        Assert.Equal(3, child.Size);

        var node = root.Single(e => e.Name == "a");
        foreach (var name in new[] { "b", "c", "d" })
        {
            node = Assert.Single(await ops.ListAsync(repo.RepoPath, node.Oid));
            Assert.Equal(name, node.Name);
        }

        Assert.Equal("deep.txt", Assert.Single(await ops.ListAsync(repo.RepoPath, node.Oid)).Name);
    }

    [Fact]
    public async Task ListAllPathsAsync_ReturnsEveryFilePath()
    {
        using var repo = new TempRepo();
        repo.WriteFile("root.txt", "1");
        repo.WriteFile("dir one/a+b [1].txt", "2");
        repo.WriteFile("папка/файл.txt", "3");
        repo.Commit("First");
        var ops = new RepoTreeOps(repo.Runner);

        var paths = new List<string>();
        await foreach (var path in ops.ListAllPathsAsync(repo.RepoPath, "HEAD"))
        {
            paths.Add(path);
        }

        Assert.Equal(["dir one/a+b [1].txt", "root.txt", "папка/файл.txt"], paths.Order(StringComparer.Ordinal).ToArray());
    }
}
