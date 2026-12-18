using System.ComponentModel;
using System.Diagnostics;
using Woodpile.Core.Infra;

namespace Woodpile.App;

public sealed class PlatformShell : IPlatformShell
{
    public void OpenFolder(string path)
    {
        var fullPath = NormalizePath(path);
        if (OperatingSystem.IsWindows())
        {
            var info = new ProcessStartInfo("explorer.exe")
            {
                UseShellExecute = false,
                WorkingDirectory = fullPath,
            };
            info.ArgumentList.Add(fullPath);
            Process.Start(info);
            return;
        }

        if (OperatingSystem.IsMacOS())
        {
            StartProcess("open", [fullPath], fullPath);
            return;
        }

        StartProcess("xdg-open", [fullPath], fullPath);
    }

    public void OpenInVsCode(string path, string? command = null)
    {
        var fullPath = NormalizePath(path);
        var executable = string.IsNullOrWhiteSpace(command) ? "code" : command.Trim();
        StartShell(executable, $"\"{fullPath}\"", fullPath);
    }

    public void OpenTerminal(string path, string? command = null)
    {
        var fullPath = NormalizePath(path);
        if (!string.IsNullOrWhiteSpace(command))
        {
            StartShell(command.Trim(), $"\"{fullPath}\"", fullPath);
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            try
            {
                StartShell("wt.exe", $"-d \"{fullPath}\"", fullPath);
            }
            catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
            {
                StartShell("cmd.exe", $"/K cd /d \"{fullPath}\"", fullPath);
            }

            return;
        }

        if (OperatingSystem.IsMacOS())
        {
            StartProcess("open", ["-a", "Terminal", fullPath], fullPath);
            return;
        }

        var candidates = new (string FileName, string[] Arguments)[]
        {
            ("x-terminal-emulator", [$"--working-directory={fullPath}"]),
            ("gnome-terminal", [$"--working-directory={fullPath}"]),
            ("konsole", ["--workdir", fullPath]),
            ("xfce4-terminal", [$"--working-directory={fullPath}"]),
        };
        foreach (var candidate in candidates)
        {
            try
            {
                StartProcess(candidate.FileName, candidate.Arguments, fullPath);
                return;
            }
            catch (Win32Exception)
            {
            }
        }

        throw new InvalidOperationException("No terminal emulator was found.");
    }

    private static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Path is required.", nameof(path));
        }

        return Path.GetFullPath(path);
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
