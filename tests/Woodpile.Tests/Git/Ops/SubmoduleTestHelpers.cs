using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

internal static class SubmoduleTestHelpers
{
    public const string SubmodulePath = "libs/child";

    public static TempRepo CreateChild()
    {
        var child = new TempRepo();
        child.WriteFile("child.txt", "one");
        child.Commit("Child first");
        return child;
    }

    public static TempRepo CreateParentWithSubmodule(TempRepo child)
    {
        var parent = new TempRepo();
        parent.WriteFile("file.txt", "parent");
        parent.Commit("Parent base");
        parent.Run("submodule", "--quiet", "add", child.RepoPath, SubmodulePath);
        parent.Commit("Add submodule");
        return parent;
    }

    public static string MoveSubmoduleToNewCommit(TempRepo parent, TempRepo child)
    {
        child.WriteFile("child.txt", "two");
        child.Commit("Child second");
        var newSha = child.Run("rev-parse", "HEAD").StandardOutput.Trim();
        parent.Run("-C", SubmodulePath, "fetch", "--quiet", "origin");
        parent.Run("-C", SubmodulePath, "checkout", "--quiet", newSha);
        return newSha;
    }
}
