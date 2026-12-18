using System.ComponentModel;
using System.Diagnostics;
using Woodpile.Core.Infra;

namespace Woodpile.App;

public sealed class PlatformShell : IPlatformShell
{
    public void OpenFolder(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            StartShell("explorer.exe", $"\"{path}\"", path);
            return;
        }

        if (OperatingSystem.IsMacOS())
        {
            StartProcess("open", [path], path);
            return;
        }

        StartProcess("xdg-open", [path], path);
    }

    public void OpenInVsCode(string path)
    {
        StartShell("code", $"\"{path}\"", path);
    }

    public void OpenTerminal(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                StartShell("wt.exe", $"-d \"{path}\"", path);
            }
            catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
            {
                StartShell("cmd.exe", $"/K cd /d \"{path}\"", path);
            }

            return;
        }

        if (OperatingSystem.IsMacOS())
        {
            StartProcess("open", ["-a", "Terminal", path], path);
            return;
        }

        var candidates = new (string FileName, string[] Arguments)[]
        {
            ("x-terminal-emulator", [$"--working-directory={path}"]),
            ("gnome-terminal", [$"--working-directory={path}"]),
            ("konsole", ["--workdir", path]),
            ("xfce4-terminal", [$"--working-directory={path}"]),
        };
        foreach (var candidate in candidates)
        {
            try
            {
                StartProcess(candidate.FileName, candidate.Arguments, path);
                return;
            }
            catch (Win32Exception)
            {
            }
        }

        throw new InvalidOperationException("No terminal emulator was found.");
    }

    private static void StartShell(string fileName, string arguments, string workingDirectory)
    {
        Process.Start(new ProcessStartInfo(fileName, arguments)
        {
            UseShellExecute = true,
            WorkingDirectory = workingDirectory,
        });
    }

    private static void StartProcess(string fileName, IReadOnlyList<string> arguments, string workingDirectory)
    {
        var info = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            WorkingDirectory = workingDirectory,
        };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        Process.Start(info);
    }
}
