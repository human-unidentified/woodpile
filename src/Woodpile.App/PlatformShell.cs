using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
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

    public void OpenFile(string path)
    {
        var fullPath = NormalizePath(path);
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
        {
            Process.Start(new ProcessStartInfo(fullPath) { UseShellExecute = true });
            return;
        }

        StartProcess("xdg-open", [fullPath], Path.GetDirectoryName(fullPath) ?? Environment.CurrentDirectory);
    }

    public void OpenUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            throw new ArgumentException("URL is required.", nameof(url));
        }

        var target = url.Trim();
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            return;
        }

        StartProcess("xdg-open", [target], Environment.CurrentDirectory);
    }

    public void OpenInEditor(string? command, string path)
    {
        var fullPath = NormalizePath(path);
        var executable = string.IsNullOrWhiteSpace(command) ? "code" : command.Trim();
        var workingDirectory = Directory.Exists(fullPath)
            ? fullPath
            : Path.GetDirectoryName(fullPath) ?? Environment.CurrentDirectory;
        StartShell(executable, [fullPath], workingDirectory);
    }

    public void OpenTerminal(string path, string? command = null)
    {
        var fullPath = NormalizePath(path);
        if (!string.IsNullOrWhiteSpace(command))
        {
            StartShell(command.Trim(), [fullPath], fullPath);
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            try
            {
                StartShell("wt.exe", ["-d", fullPath], fullPath);
            }
            catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
            {
                StartShell("cmd.exe", ["/K", "cd", "/d", fullPath], fullPath);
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

    public void DeleteToRecycleBin(string path)
    {
        var fullPath = NormalizePath(path);
        var root = Path.GetPathRoot(fullPath) ?? string.Empty;
        if (fullPath.Length > root.Length)
        {
            fullPath = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        if (!File.Exists(fullPath) && !Directory.Exists(fullPath))
        {
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            var operation = new ShFileOperation
            {
                Func = 0x0003,
                From = fullPath + "\0",
                Flags = 0x0040 | 0x0010 | 0x0004 | 0x0400,
            };
            var result = SHFileOperationW(ref operation);
            if (result != 0)
            {
                throw new InvalidOperationException($"Failed to move '{fullPath}' to the Recycle Bin (error {result}).");
            }

            return;
        }

        if (Directory.Exists(fullPath))
        {
            Directory.Delete(fullPath, recursive: true);
        }
        else
        {
            File.Delete(fullPath);
        }
    }

    private static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Path is required.", nameof(path));
        }

        return Path.GetFullPath(path);
    }

    private static void StartShell(string fileName, IReadOnlyList<string> arguments, string workingDirectory)
    {
        var info = new ProcessStartInfo(fileName)
        {
            UseShellExecute = true,
            WorkingDirectory = workingDirectory,
        };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        Process.Start(info);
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

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    private static extern int SHFileOperationW(ref ShFileOperation fileOperation);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOperation
    {
        public IntPtr Hwnd;
        public uint Func;
        public string? From;
        public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)]
        public bool AnyOperationsAborted;
        public IntPtr NameMappings;
        public string? ProgressTitle;
    }
}
