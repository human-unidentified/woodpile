using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

internal static class SubmoduleTestHelpers
{
    public const string SubmodulePath = "libs/child";

    public static TempRepo CreateChild() =>
        SharedStart.Create(nameof(CreateChild), child =>
        {
            child.WriteFile("child.txt", "one");
            child.Commit("Child first");
        });

    public static TempRepo CreateParentWithSubmodule(TempRepo child)
    {
        var parent = new TempRepo();
        parent.WriteFile("file.txt", "parent");
        parent.Commit("Parent base");
        parent.Run("submodule", "--quiet", "add", child.RepoPath, SubmodulePath);
        parent.Commit("Add submodule");
        return parent;
    }

    /// <summary>
    /// Clones the parent with a submodule on a commit that its parent published, but that no remote branch of the
    /// submodule has any more. Nobody worked in the clone.
    /// </summary>
    public static string ClonePublished(TempRepo child, TempRepo parent, TempRepo holder, bool shallow)
    {
        var clone = Path.Combine(holder.RepoPath, "clone");
        var submodule = Path.Combine(clone, "libs", "child");
        if (shallow)
        {
            child.Run("config", "uploadpack.allowAnySHA1InWant", "true");
            parent.Run("config", "--file", ".gitmodules", "submodule." + SubmodulePath + ".url", new Uri(child.RepoPath).AbsoluteUri);
            parent.Run("config", "--file", ".gitmodules", "submodule." + SubmodulePath + ".shallow", "true");
            MoveSubmoduleToNewCommit(parent, child);
            parent.Commit("Publish");
            child.Run("commit", "--quiet", "--allow-empty", "-m", "Later");
            child.Run("commit", "--quiet", "--allow-empty", "-m", "Latest");
            holder.Run("clone", "--quiet", "--recurse-submodules", parent.RepoPath, clone);
            return clone;
        }

        child.Run("switch", "--quiet", "-c", "topic");
        MoveSubmoduleToNewCommit(parent, child);
        parent.Commit("Publish");
        child.Run("switch", "--quiet", "main");
        holder.Run("clone", "--quiet", "--recurse-submodules", parent.RepoPath, clone);
        child.Run("branch", "--quiet", "-D", "topic");
        holder.Run("-C", submodule, "fetch", "--quiet", "--prune");
        return clone;
    }

    public static string MoveSubmoduleToNewCommit(TempRepo parent, TempRepo child)
    {
        child.WriteFile("child.txt", "two");
        child.Run("add", "-A");
        // Two commits in the same second with the same parent and content are the same commit without the unique line.
        child.Run("commit", "--quiet", "--allow-empty", "-m", "Child second", "-m", Guid.NewGuid().ToString());
        var newSha = child.Run("rev-parse", "HEAD").StandardOutput.Trim();
        parent.Run("-C", SubmodulePath, "fetch", "--quiet", "origin");
        parent.Run("-C", SubmodulePath, "checkout", "--quiet", newSha);
        return newSha;
    }
}
