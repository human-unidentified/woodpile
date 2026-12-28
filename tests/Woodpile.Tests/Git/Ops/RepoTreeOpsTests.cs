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
        Assert.Equal(head, await ops.ResolveCommitAsync(repo.RepoPath, "refs/tags/v1"));
        Assert.Equal(head, await ops.ResolveCommitAsync(repo.RepoPath, head));
    }

    [Fact]
    public async Task ResolveCommitAsync_ExactRefRejectsNonCommitAndDwim()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "a");
        repo.Commit("First");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("tag", "refs/heads/missing");
        var blob = repo.Run("rev-parse", "HEAD:a.txt").StandardOutput.Trim();
        repo.Run("tag", "blob", blob);
        var ops = new RepoTreeOps(repo.Runner);

        await Assert.ThrowsAsync<GitException>(() => ops.ResolveCommitAsync(repo.RepoPath, "refs/heads/missing"));
        await Assert.ThrowsAsync<GitException>(() => ops.ResolveCommitAsync(repo.RepoPath, "refs/tags/blob"));
        Assert.Equal(head, await ops.ResolveCommitAsync(repo.RepoPath, "refs/tags/refs/heads/missing"));
    }

    [Fact]
    public async Task ObjectFormatHelpers_WorkForSha1AndSha256Repositories()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "a\n");
        repo.Commit("First");
        var ops = new RepoTreeOps(repo.Runner);
        var sha1 = (await repo.Runner.RunAsync(repo.RepoPath, ["rev-parse", "HEAD"])).StandardOutput.Trim();
        Assert.Equal(40, await ops.ReadObjectIdLengthAsync(repo.RepoPath));
        Assert.True(await ops.HasObjectPrefixAsync(repo.RepoPath, sha1[..7]));
        Assert.False(await ops.HasObjectPrefixAsync(repo.RepoPath, "00000000000000000000"));

        var path = Directory.CreateTempSubdirectory("woodpile-ops-sha256-").FullName;
        try
        {
            await repo.Runner.RunAsync(path, ["init", "--quiet", "-b", "main", "--object-format=sha256"]);
            await repo.Runner.RunAsync(path,
                ["-c", "user.name=Test", "-c", "user.email=test@example.com", "commit", "--quiet", "--allow-empty", "-m", "First"]);
            var sha256 = (await repo.Runner.RunAsync(path, ["rev-parse", "HEAD"])).StandardOutput.Trim();
            Assert.Equal(64, await ops.ReadObjectIdLengthAsync(path));
            Assert.True(await ops.HasObjectPrefixAsync(path, sha256[..40]));
            Assert.False(await ops.HasObjectPrefixAsync(path, new string('0', 40)));
        }
        finally
        {
            TestDirectory.Delete(path);
        }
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
    public async Task ListAsync_GitlinkAndSymlink_KeepKindsAndReadSymlinkTargetFromGit()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "a\n");
        repo.Commit("First");
        var commit = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("link-source", "dir/file.txt");
        var blob = repo.Run("hash-object", "-w", "link-source").StandardOutput.Trim();
        File.Delete(Path.Combine(repo.RepoPath, "link-source"));
        repo.Run("update-index", "--add", "--cacheinfo", "120000", blob, "link");
        repo.Run("update-index", "--add", "--cacheinfo", "160000", commit, "sub");
        repo.Run("commit", "--quiet", "-m", "Add link and submodule");
        var ops = new RepoTreeOps(repo.Runner);

        var entries = await ops.ListAsync(repo.RepoPath, "HEAD");

        var link = entries.Single(entry => entry.Name == "link");
        Assert.Equal(TreeEntryKind.Symlink, link.Kind);
        Assert.Equal(blob, link.Oid);
        var content = await ops.ReadBlobAsync(repo.RepoPath, link.Oid, link.Size!.Value, 1024);
        Assert.Equal(BlobContentKind.Text, content.Kind);
        Assert.Equal("dir/file.txt", content.Text);
        var submodule = entries.Single(entry => entry.Name == "sub");
        Assert.Equal(TreeEntryKind.Submodule, submodule.Kind);
        Assert.Equal(commit, submodule.Oid);
        Assert.Null(submodule.Size);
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

    [Fact]
    public async Task ResolveTreeAsync_ReturnsTheRootTreeOid_AndListAllPathsAcceptsIt()
    {
        using var repo = new TempRepo();
        repo.WriteFile("src/a.txt", "a\n");
        repo.WriteFile("папка/файл.txt", "b\n");
        repo.Commit("First");
        var commit = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var expectedTree = repo.Run("rev-parse", "HEAD^{tree}").StandardOutput.Trim();
        var ops = new RepoTreeOps(repo.Runner);

        var tree = await ops.ResolveTreeAsync(repo.RepoPath, commit);

        Assert.Equal(expectedTree, tree);
        var paths = new List<string>();
        await foreach (var path in ops.ListAllPathsAsync(repo.RepoPath, tree))
        {
            paths.Add(path);
        }

        Assert.Equal(["src/a.txt", "папка/файл.txt"], paths.Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public async Task ResolveTreeAsync_UnknownCommit_Throws()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "a\n");
        repo.Commit("First");
        var ops = new RepoTreeOps(repo.Runner);

        await Assert.ThrowsAsync<GitException>(() => ops.ResolveTreeAsync(repo.RepoPath, "0000000000000000000000000000000000000000"));
    }
}
