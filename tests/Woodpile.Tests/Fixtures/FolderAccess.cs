using System.Diagnostics;

namespace Woodpile.Tests.Fixtures;

/// <summary>
/// Takes a right on one folder away from everyone. Call <see cref="Reset"/> before the folder is deleted.
/// It has no effect for some accounts, so the test needs the matching <see cref="MachineAbility"/>.
/// </summary>
internal static class FolderAccess
{
    // The SID of "Everyone". Its name depends on the language of Windows.
    private const string Everyone = "*S-1-1-0";

    public static void DenyList(string folder) => Deny(folder, "RD", UnixFileMode.None);

    /// <summary>On Windows a file in the folder can still be deleted. On other systems it cannot.</summary>
    public static void DenyCreate(string folder) =>
        Deny(folder, "WD,AD", UnixFileMode.UserRead | UnixFileMode.UserExecute);

    public static void Reset(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            Icacls(folder, "/remove:d", Everyone);
        }
        else
        {
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private static void Deny(string folder, string rights, UnixFileMode mode)
    {
        if (OperatingSystem.IsWindows())
        {
            Icacls(folder, "/deny", $"{Everyone}:({rights})");
        }
        else
        {
            File.SetUnixFileMode(folder, mode);
        }
    }

    private static void Icacls(string folder, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("icacls", [Path.GetFullPath(folder), .. arguments])
        {
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        })!;
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }
}
