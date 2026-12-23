namespace Woodpile.Tests.Fixtures;

internal static class IgnoreRules
{
    public static string AddLinkedWorktree(TempRepo repo)
    {
        var path = Path.Combine(repo.RepoPath, ".worktrees", "linked");
        repo.Run("worktree", "add", "--quiet", "-b", "linked", path);
        return path;
    }

    public static string RuleFile(TempRepo repo, string tree, IgnoreSource source) => source switch
    {
        IgnoreSource.RootIgnoreFile => Path.Combine(tree, ".gitignore"),
        IgnoreSource.NestedIgnoreFile => Path.Combine(tree, "src", ".gitignore"),
        IgnoreSource.InfoExclude => Path.Combine(repo.RepoPath, ".git", "info", "exclude"),
        _ => Path.Combine(repo.RepoPath, ".git", "my-ignore"),
    };

    // Returns the folder that the new rule ignores.
    public static string Ignore(TempRepo repo, string tree, IgnoreSource source)
    {
        var file = RuleFile(repo, tree, source);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, source == IgnoreSource.NestedIgnoreFile ? "out/\n" : "bin/\n");
        if (source == IgnoreSource.ExcludesFile)
        {
            repo.Run("config", "core.excludesFile", file);
        }

        return source == IgnoreSource.NestedIgnoreFile ? "src/out" : "bin";
    }
}
