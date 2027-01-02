using System.Runtime.CompilerServices;

namespace Woodpile.Tests.Fixtures;

internal static class GitTestEnvironment
{
    [ModuleInitializer]
    internal static void IsolateGitConfig()
    {
        // Submodule tests clone from local paths, and git blocks the file protocol for submodules by default.
        var testConfig = Path.Combine(Path.GetTempPath(), $"woodpile-test-gitconfig-{Environment.ProcessId}");

        // Each extra git process costs 10-100 ms on Windows: no auto maintenance after a commit, and no sample
        // hooks to copy on "git init". Some tests write to .git/hooks and .git/info/exclude, so both must exist.
        var templates = Directory.CreateTempSubdirectory("woodpile-git-templates-").FullName;
        Directory.CreateDirectory(Path.Combine(templates, "hooks"));
        Directory.CreateDirectory(Path.Combine(templates, "info"));
        File.WriteAllText(Path.Combine(templates, "info", "exclude"), string.Empty);
        File.WriteAllText(
            testConfig,
            "[protocol \"file\"]\n\tallow = always\n"
            + "[core]\n\tfsmonitor = false\n\tfsync = none\n[gc]\n\tauto = 0\n[maintenance]\n\tauto = false\n"
            + $"[init]\n\ttemplateDir = {templates.Replace('\\', '/')}\n"
            // git also reads ~/.config/git/ignore and attributes. These files do not exist, so git reads nothing.
            + $"[core]\n\texcludesFile = {templates.Replace('\\', '/')}/no-ignore\n\tattributesFile = {templates.Replace('\\', '/')}/no-attributes\n");

        // Git Bash sets these. The askpass tests need a user with no askpass program of its own.
        Environment.SetEnvironmentVariable("GIT_ASKPASS", null);
        Environment.SetEnvironmentVariable("SSH_ASKPASS", null);
        Environment.SetEnvironmentVariable("GIT_CONFIG_NOSYSTEM", "1");
        Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", testConfig);
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                File.Delete(testConfig);
                Directory.Delete(templates, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        };
    }
}
