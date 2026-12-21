namespace Woodpile.Git.Running;

public static class CommitGraph
{
    private const int ChunkEntrySize = 12;

    public static bool Exists(string repoPath)
    {
        var commonDir = ResolveCommonDir(repoPath);
        var infoDir = Path.Combine(commonDir, "objects", "info");
        return File.Exists(Path.Combine(infoDir, "commit-graph"))
            || File.Exists(Path.Combine(infoDir, "commit-graphs", "commit-graph-chain"));
    }

    public static bool HasChangedPathFilters(string repoPath)
    {
        var infoDir = Path.Combine(ResolveCommonDir(repoPath), "objects", "info");
        var layers = new List<string>();
        var chainFile = Path.Combine(infoDir, "commit-graphs", "commit-graph-chain");
        if (File.Exists(chainFile))
        {
            try
            {
                foreach (var line in File.ReadLines(chainFile))
                {
                    var hash = line.Trim();
                    if (hash.Length > 0)
                    {
                        layers.Add(Path.Combine(infoDir, "commit-graphs", $"graph-{hash}.graph"));
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
        else
        {
            layers.Add(Path.Combine(infoDir, "commit-graph"));
        }

        return layers.Count > 0 && layers.All(HasBloomChunks);
    }

    private static bool HasBloomChunks(string graphFile)
    {
        try
        {
            using var stream = new FileStream(graphFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var header = new byte[8];
            if (stream.Read(header, 0, header.Length) != header.Length
                || header[0] != (byte)'C' || header[1] != (byte)'G' || header[2] != (byte)'P' || header[3] != (byte)'H')
            {
                return false;
            }

            var chunkCount = header[6];
            var entry = new byte[ChunkEntrySize];
            var hasIndex = false;
            var hasData = false;
            for (var i = 0; i < chunkCount; i++)
            {
                if (stream.Read(entry, 0, entry.Length) != entry.Length)
                {
                    return false;
                }

                var id = System.Text.Encoding.ASCII.GetString(entry, 0, 4);
                hasIndex |= id == "BIDX";
                hasData |= id == "BDAT";
            }

            return hasIndex && hasData;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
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
