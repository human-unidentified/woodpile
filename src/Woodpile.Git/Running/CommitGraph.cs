namespace Woodpile.Git.Running;

public static class CommitGraph
{
    public static bool Exists(string repoPath)
    {
        var commonDir = ResolveCommonDir(repoPath);
        var infoDir = Path.Combine(commonDir, "objects", "info");
        return File.Exists(Path.Combine(infoDir, "commit-graph"))
            || File.Exists(Path.Combine(infoDir, "commit-graphs", "commit-graph-chain"));
    }

    private static string ResolveCommonDir(string repoPath)
    {
        var gitDir = Path.GetFullPath(Path.Combine(repoPath, ".git"));
        if (File.Exists(gitDir))
        {
            var pointer = ReadGitDirPointer(gitDir);
            if (!string.IsNullOrEmpty(pointer))
            {
                gitDir = ResolvePath(repoPath, pointer);
            }
        }

        var commonDirFile = Path.Combine(gitDir, "commondir");
        if (File.Exists(commonDirFile))
        {
            var pointer = File.ReadLines(commonDirFile).FirstOrDefault()?.Trim();
            if (!string.IsNullOrEmpty(pointer))
            {
                gitDir = ResolvePath(gitDir, pointer);
            }
        }

        return gitDir;
    }

    private static string? ReadGitDirPointer(string path)
    {
        foreach (var line in File.ReadLines(path))
        {
            if (line.StartsWith("gitdir:", StringComparison.OrdinalIgnoreCase))
            {
                return line["gitdir:".Length..].Trim();
            }
        }

        return null;
    }

    private static string ResolvePath(string baseDirectory, string value) =>
        Path.IsPathRooted(value)
            ? Path.GetFullPath(value)
            : Path.GetFullPath(Path.Combine(baseDirectory, value));
}
