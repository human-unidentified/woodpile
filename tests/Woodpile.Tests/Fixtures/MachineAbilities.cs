using System.Collections.Concurrent;
using Woodpile.Git.Running;

namespace Woodpile.Tests.Fixtures;

internal static class MachineAbilities
{
    private static readonly ConcurrentDictionary<MachineAbility, string?> Reasons = new();

    /// <returns>Null when this machine has the ability.</returns>
    public static string? MissingReason(MachineAbility ability) => Reasons.GetOrAdd(ability, FindReason);

    private static string? FindReason(MachineAbility ability) => ability switch
    {
        MachineAbility.LockFile when !OperatingSystem.IsWindows() => "Only Windows locks an open file.",
        MachineAbility.LockFile => null,
        MachineAbility.DenyNewFile when !OperatingSystem.IsWindows() =>
            "Only on Windows can a folder deny a new file and allow a deletion.",
        MachineAbility.GitLastModified => GitLastModifiedReason(),
        MachineAbility.GitReftable => GitReftableReason(),
        MachineAbility.LineBreakInPath when OperatingSystem.IsWindows() => "Windows allows no line break in a file name.",
        MachineAbility.LineBreakInPath => null,
        MachineAbility.IgnoreCaseInPath when OperatingSystem.IsLinux() => "On Linux, file names with another letter case are different files.",
        MachineAbility.IgnoreCaseInPath => null,
        _ => Works(ability) ? null : $"This account or shell cannot test it: {ability} has no effect.",
    };

    private static string? GitReftableReason()
    {
        try
        {
            var location = new GitLocator().LocateAsync().GetAwaiter().GetResult();
            var result = new GitRunner(location.ExecutablePath).RunAsync(
                RepositoryRoot.Locate(), ["refs", "migrate", "-h"], new GitOptions { ThrowOnError = false }).GetAwaiter().GetResult();
            return (result.StandardOutput + result.StandardError).Contains("--ref-format", StringComparison.Ordinal)
                ? null : "This Git does not support reftable migration.";
        }
        catch (Exception exception) when (exception is GitNotFoundException or GitException or IOException)
        {
            return "Git reftable migration is unavailable.";
        }
    }

    private static string? GitLastModifiedReason()
    {
        try
        {
            var location = new GitLocator().LocateAsync().GetAwaiter().GetResult();
            if (!GitVersion.TryParse(location.Version, out var version) || version < new GitVersion(2, 54, 0))
            {
                return "Git 2.54 or later is required for last-modified.";
            }

            var runner = new GitRunner(location.ExecutablePath);
            var result = runner.RunAsync(RepositoryRoot.Locate(), ["last-modified", "-h"],
                new GitOptions { ThrowOnError = false }).GetAwaiter().GetResult();
            return (result.StandardOutput + result.StandardError).Contains("--max-depth", StringComparison.Ordinal)
                ? null : "This Git does not support last-modified --max-depth.";
        }
        catch (Exception exception) when (exception is GitNotFoundException or GitException or IOException)
        {
            return "Git last-modified is unavailable.";
        }
    }

    // An administrator in Git Bash has the backup privilege on, and root ignores the rights too. Then Windows still
    // denies a new file, but not a new folder or a list. So each right has its own probe.
    private static bool Works(MachineAbility ability)
    {
        var folder = Directory.CreateTempSubdirectory("woodpile-ability-").FullName;
        var probe = Path.Combine(folder, "probe");
        try
        {
            switch (ability)
            {
                case MachineAbility.DenyList:
                    FolderAccess.DenyList(folder);
                    return IsDenied(() => Directory.GetFileSystemEntries(folder));
                case MachineAbility.DenyNewFile:
                    FolderAccess.DenyCreate(folder);
                    return IsDenied(() => File.WriteAllText(probe, string.Empty));
                case MachineAbility.DenyNewFolder:
                    FolderAccess.DenyCreate(folder);
                    return IsDenied(() => Directory.CreateDirectory(probe));
                default:
                    return !IsDenied(() => File.CreateSymbolicLink(probe, "target"));
            }
        }
        finally
        {
            FolderAccess.Reset(folder);
            TestDirectory.Delete(folder);
        }
    }

    private static bool IsDenied(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }
}
