using System.Diagnostics;
using System.Text;
using Woodpile.Platform.Processes;
using Woodpile.Platform.Shell;

namespace Woodpile.Git.Running;

public sealed class GitLocator
{
    private readonly IFileSystem _fileSystem;
    private readonly IEnvironment _environment;

    public GitLocator(IFileSystem? fileSystem = null, IEnvironment? environment = null)
    {
        _fileSystem = fileSystem ?? new SystemFileSystem();
        _environment = environment ?? new SystemEnvironment();
    }

    public string? FindExecutable(string? configuredPath = null)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath) && _fileSystem.FileExists(configuredPath))
        {
            return configuredPath;
        }

        var executableName = _environment.IsWindows ? "git.exe" : "git";

        foreach (var directory in _environment.GetPathDirectories())
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                continue;
            }

            var candidate = Path.Combine(directory, executableName);
            if (_fileSystem.FileExists(candidate))
            {
                return candidate;
            }
        }

        foreach (var candidate in GetPlatformCandidates(executableName))
        {
            if (_fileSystem.FileExists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    public async Task<GitLocation> LocateAsync(string? configuredPath = null, CancellationToken cancellationToken = default)
    {
        var executablePath = FindExecutable(configuredPath)
            ?? throw new GitNotFoundException("Git executable was not found. Install Git or set its path in settings.");

        var psi = new ProcessStartInfo
        {
            FileName = executablePath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.ArgumentList.Add("--version");

        try
        {
            using var process = new Process { StartInfo = psi };
            if (!process.Start())
            {
                throw new GitNotFoundException($"Failed to start git at '{executablePath}'.");
            }

            using var cancellationRegistration = cancellationToken.Register(() => process.TryKill());
            var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);

            if (process.ExitCode != 0)
            {
                throw new GitNotFoundException($"Failed to run git at '{executablePath}': {stderr.Trim()}");
            }

            var versionText = stdout.Trim();
            const string prefix = "git version ";
            var version = versionText.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                ? versionText[prefix.Length..]
                : versionText;

            return new GitLocation(executablePath, version);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (GitNotFoundException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new GitNotFoundException($"Failed to run git at '{executablePath}': {exception.Message}", exception);
        }
    }

    private IEnumerable<string> GetPlatformCandidates(string executableName)
    {
        if (_environment.IsWindows)
        {
            foreach (var variable in new[] { "ProgramFiles", "ProgramFiles(x86)" })
            {
                var root = _environment.GetEnvironmentVariable(variable);
                if (!string.IsNullOrWhiteSpace(root))
                {
                    yield return Path.Combine(root, "Git", "cmd", executableName);
                }
            }

            var localAppData = _environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (!string.IsNullOrWhiteSpace(localAppData))
            {
                yield return Path.Combine(localAppData, "Programs", "Git", "cmd", executableName);
            }

            yield break;
        }

        yield return "/usr/bin/git";
        yield return "/usr/local/bin/git";

        if (_environment.IsMacOS)
        {
            yield return "/opt/homebrew/bin/git";
        }
    }
}
