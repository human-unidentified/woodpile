using System.Buffers.Binary;
using System.Security.Cryptography;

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

    public static bool HasChangedPathFilters(string repoPath) =>
        TryHasChangedPathFilters(repoPath, CancellationToken.None, out var hasChangedPathFilters) && hasChangedPathFilters;

    public static bool TryHasChangedPathFilters(string repoPath, out bool hasChangedPathFilters) =>
        TryHasChangedPathFilters(repoPath, CancellationToken.None, out hasChangedPathFilters);

    /// <summary>
    /// Returns true when the commit-graph state is known. A missing graph is known without filters;
    /// an unreadable, truncated or malformed graph returns false so callers do not treat it as filter-free.
    /// </summary>
    public static bool TryHasChangedPathFilters(
        string repoPath,
        CancellationToken cancellationToken,
        out bool hasChangedPathFilters)
    {
        cancellationToken.ThrowIfCancellationRequested();
        hasChangedPathFilters = false;
        try
        {
            var infoDir = Path.Combine(ResolveCommonDir(repoPath), "objects", "info");
            cancellationToken.ThrowIfCancellationRequested();
            var graphsDir = Path.Combine(infoDir, "commit-graphs");
            var chainFile = Path.Combine(graphsDir, "commit-graph-chain");
            var layers = new List<string>();
            if (File.Exists(chainFile))
            {
                foreach (var line in File.ReadLines(chainFile))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var hash = line.Trim();
                    if (hash.Length == 0)
                    {
                        continue;
                    }

                    if (hash.Length is not (40 or 64) || !hash.All(char.IsAsciiHexDigit))
                    {
                        return false;
                    }

                    layers.Add(Path.Combine(graphsDir, $"graph-{hash}.graph"));
                }

                if (layers.Count == 0)
                {
                    return false;
                }
            }
            else
            {
                var graphFile = Path.Combine(infoDir, "commit-graph");
                if (Directory.Exists(graphFile))
                {
                    return false;
                }

                if (!File.Exists(graphFile))
                {
                    return true;
                }

                layers.Add(graphFile);
            }

            var allHaveBloomChunks = true;
            foreach (var layer in layers)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!TryLayerHasBloomChunks(layer, cancellationToken, out var hasBloomChunks))
                {
                    return false;
                }

                allHaveBloomChunks &= hasBloomChunks;
            }

            hasChangedPathFilters = allHaveBloomChunks;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return false;
        }
    }

    private static bool TryLayerHasBloomChunks(
        string graphFile,
        CancellationToken cancellationToken,
        out bool hasBloomChunks)
    {
        cancellationToken.ThrowIfCancellationRequested();
        hasBloomChunks = false;
        if (Directory.Exists(graphFile) || !File.Exists(graphFile))
        {
            return false;
        }

        try
        {
            using var stream = new FileStream(graphFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var header = new byte[8];
            cancellationToken.ThrowIfCancellationRequested();
            if (!TryReadExactly(stream, header)
                || header[0] != (byte)'C' || header[1] != (byte)'G' || header[2] != (byte)'P' || header[3] != (byte)'H'
                || header[4] != 1 || header[5] is not (1 or 2))
            {
                return false;
            }

            var chunkCount = header[6];
            if (chunkCount == 0)
            {
                return false;
            }

            var hashLength = header[5] == 1 ? 20 : 32;
            var tableEnd = 8L + (chunkCount + 1) * ChunkEntrySize;
            var dataEnd = stream.Length - hashLength;
            if (dataEnd < tableEnd)
            {
                return false;
            }

            var entry = new byte[ChunkEntrySize];
            var chunks = new List<GraphChunk>(chunkCount);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            ulong previousOffset = 0;
            for (var i = 0; i < chunkCount; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!TryReadExactly(stream, entry))
                {
                    return false;
                }

                for (var j = 0; j < 4; j++)
                {
                    var value = entry[j];
                    if (value is not ((>= (byte)'A' and <= (byte)'Z') or (>= (byte)'0' and <= (byte)'9')))
                    {
                        return false;
                    }
                }

                var id = System.Text.Encoding.ASCII.GetString(entry, 0, 4);
                if (!ids.Add(id))
                {
                    return false;
                }

                var offset = BinaryPrimitives.ReadUInt64BigEndian(entry.AsSpan(4, 8));
                if (i == 0 ? offset != (ulong)tableEnd : offset <= previousOffset)
                {
                    return false;
                }

                if (offset >= (ulong)dataEnd)
                {
                    return false;
                }

                chunks.Add(new GraphChunk(id, offset));
                previousOffset = offset;
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (!TryReadExactly(stream, entry)
                || entry[0] != 0 || entry[1] != 0 || entry[2] != 0 || entry[3] != 0
                || BinaryPrimitives.ReadUInt64BigEndian(entry.AsSpan(4, 8)) != (ulong)dataEnd)
            {
                return false;
            }

            var hasIndex = ids.Contains("BIDX");
            var hasData = ids.Contains("BDAT");
            if (hasIndex != hasData)
            {
                return false;
            }

            if (!ids.Contains("OIDF") || !ids.Contains("OIDL") || !ids.Contains("CDAT"))
            {
                return false;
            }

            long ChunkLength(string id)
            {
                var index = chunks.FindIndex(chunk => chunk.Id == id);
                var nextOffset = index + 1 < chunks.Count ? chunks[index + 1].Offset : (ulong)dataEnd;
                return (long)nextOffset - (long)chunks[index].Offset;
            }

            var oidfLength = ChunkLength("OIDF");
            var oidlLength = ChunkLength("OIDL");
            var cdatLength = ChunkLength("CDAT");
            if (oidfLength != 256 * 4
                || oidlLength <= 0 || oidlLength % hashLength != 0
                || cdatLength <= 0 || cdatLength % (hashLength + 16) != 0)
            {
                return false;
            }

            var oidfOffset = chunks.First(chunk => chunk.Id == "OIDF").Offset;
            var fanout = new byte[256 * 4];
            cancellationToken.ThrowIfCancellationRequested();
            stream.Position = (long)oidfOffset;
            if (!TryReadExactly(stream, fanout))
            {
                return false;
            }

            uint previousFanout = 0;
            uint commitCount = 0;
            for (var i = 0; i < 256; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var value = BinaryPrimitives.ReadUInt32BigEndian(fanout.AsSpan(i * 4, 4));
                if (i > 0 && value < previousFanout)
                {
                    return false;
                }

                previousFanout = value;
                commitCount = value;
            }

            if (oidlLength != (long)commitCount * hashLength
                || cdatLength != (long)commitCount * (hashLength + 16))
            {
                return false;
            }

            cancellationToken.ThrowIfCancellationRequested();
            stream.Position = 0;
            using var hash = IncrementalHash.CreateHash(
                header[5] == 1 ? HashAlgorithmName.SHA1 : HashAlgorithmName.SHA256);
            var buffer = new byte[8192];
            var remaining = dataEnd;
            while (remaining > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                if (read == 0)
                {
                    return false;
                }

                cancellationToken.ThrowIfCancellationRequested();
                hash.AppendData(buffer, 0, read);
                remaining -= read;
            }

            cancellationToken.ThrowIfCancellationRequested();
            var expectedHash = hash.GetHashAndReset();
            var storedHash = new byte[hashLength];
            if (!TryReadExactly(stream, storedHash)
                || !CryptographicOperations.FixedTimeEquals(expectedHash, storedHash))
            {
                return false;
            }

            cancellationToken.ThrowIfCancellationRequested();
            hasBloomChunks = hasIndex;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return false;
        }
    }

    private static bool TryReadExactly(Stream stream, Span<byte> buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = stream.Read(buffer[total..]);
            if (read == 0)
            {
                return false;
            }

            total += read;
        }

        return true;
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

    private readonly record struct GraphChunk(string Id, ulong Offset);
}
