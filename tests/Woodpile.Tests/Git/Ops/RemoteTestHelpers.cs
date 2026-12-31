using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

internal static class RemoteTestHelpers
{
    private static readonly Lazy<string> EmptyBare = new(() =>
    {
        var path = CreateKeptDirectory();
        using var repo = new TempRepo();
        repo.Run("init", "--bare", "--quiet", path);
        return path;
    });

    private static readonly Lazy<(string Repo, string Other, string Bare)> Seed = new(CreateSeed);

    // Both repositories start from the same "Base commit" on main and track origin/main.
    public static void SeedRemote(TempRepo repo, TempRepo other, string barePath)
    {
        var seed = Seed.Value;
        TempRepo.CopyDirectory(seed.Bare, barePath);
        repo.CopyFrom(seed.Repo);
        other.CopyFrom(seed.Other);
        foreach (var copy in new[] { repo, other })
        {
            // Both bare folders are in the temp folder, so only the folder name of the remote URL changes.
            var config = Path.Combine(copy.RepoPath, ".git", "config");
            File.WriteAllText(config, File.ReadAllText(config).Replace(Path.GetFileName(seed.Bare), Path.GetFileName(barePath)));
        }
    }

    public static void RejectPushes(string barePath)
    {
        var hook = Path.Combine(barePath, "hooks", "pre-receive");
        Directory.CreateDirectory(Path.GetDirectoryName(hook)!);
        File.WriteAllText(hook, "#!/bin/sh\nexit 1\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    public static string CreateBareRemote()
    {
        var path = Directory.CreateTempSubdirectory("woodpile-remote-").FullName;
        TempRepo.CopyDirectory(EmptyBare.Value, path);
        return path;
    }

    public static void DeleteDirectory(string path) => TestDirectory.Delete(path);

    private static (string Repo, string Other, string Bare) CreateSeed()
    {
        var bare = CreateBareRemote();
        var repo = new TempRepo();
        var other = new TempRepo();
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            repo.Dispose();
            other.Dispose();
            DeleteDirectory(bare);
        };
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base commit");
        repo.Run("remote", "add", "origin", bare);
        repo.Run("push", "--quiet", "-u", "origin", "main");
        other.Run("remote", "add", "origin", bare);
        other.Run("fetch", "--quiet", "origin");
        other.Run("checkout", "--quiet", "-B", "main", "origin/main");
        return (repo.RepoPath, other.RepoPath, bare);
    }

    private static string CreateKeptDirectory()
    {
        var path = Directory.CreateTempSubdirectory("woodpile-start-").FullName;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => DeleteDirectory(path);
        return path;
    }
}
