using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

internal static class RemoteTestHelpers
{
    // Both repositories start from the same "Base commit" on main and track origin/main.
    public static void SeedRemote(TempRepo repo, TempRepo other, string barePath)
    {
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base commit");
        repo.Run("remote", "add", "origin", barePath);
        repo.Run("push", "--quiet", "-u", "origin", "main");
        other.Run("remote", "add", "origin", barePath);
        other.Run("fetch", "--quiet", "origin");
        other.Run("checkout", "--quiet", "-B", "main", "origin/main");
    }

    public static string CreateBareRemote(TempRepo repo)
    {
        var path = Directory.CreateTempSubdirectory("woodpile-remote-").FullName;
        repo.Run("init", "--bare", "--quiet", path);
        return path;
    }

    public static void DeleteDirectory(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(path, recursive: true);
    }
}
