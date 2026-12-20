using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Woodpile.Core.Search;

public static class PathIndexCache
{
    private const int CurrentVersion = 2;
    private static readonly byte[] Magic = [0x57, 0x50, 0x50, 0x49];

    public static string GetCachePath(string cacheRoot, string repositoryIdentity)
    {
        var normalized = Path.GetFullPath(repositoryIdentity).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (OperatingSystem.IsWindows())
        {
            normalized = normalized.ToLowerInvariant();
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        var directory = Convert.ToHexString(hash).ToLowerInvariant();
        return Path.Combine(cacheRoot, directory, "paths.bin");
    }

    public static PathIndex? Load(string cachePath)
    {
        try
        {
            if (!File.Exists(cachePath))
            {
                return null;
            }

            using var stream = new FileStream(cachePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var reader = new BinaryReader(stream, Encoding.UTF8);
            var magic = reader.ReadBytes(Magic.Length);
            if (magic.Length != Magic.Length || !magic.AsSpan().SequenceEqual(Magic))
            {
                return null;
            }

            if (reader.ReadInt32() != CurrentVersion)
            {
                return null;
            }

            var complete = reader.ReadBoolean();
            var index = PathIndex.ReadFrom(reader);
            index.SetComplete(complete);
            return index;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or EndOfStreamException or ArgumentException)
        {
            return null;
        }
    }

    public static void Save(string cachePath, PathIndex index)
    {
        ArgumentNullException.ThrowIfNull(index);
        var directory = Path.GetDirectoryName(cachePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = $"{cachePath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(Magic);
                writer.Write(CurrentVersion);
                writer.Write(index.IsComplete);
                index.WriteTo(writer);
            }

            File.Move(tempPath, cachePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
    }
}
