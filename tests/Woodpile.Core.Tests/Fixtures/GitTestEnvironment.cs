using System.Runtime.CompilerServices;

namespace Woodpile.Core.Tests.Fixtures;

internal static class GitTestEnvironment
{
    [ModuleInitializer]
    internal static void IsolateGitConfig()
    {
        // Submodule tests clone from local paths, and git blocks the file protocol for submodules by default.
        var testConfig = Path.Combine(Path.GetTempPath(), $"woodpile-test-gitconfig-{Environment.ProcessId}");
        File.WriteAllText(testConfig, "[protocol \"file\"]\n\tallow = always\n");

        Environment.SetEnvironmentVariable("GIT_CONFIG_NOSYSTEM", "1");
        Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", testConfig);
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { File.Delete(testConfig); } catch (IOException) { }
        };
    }
}
