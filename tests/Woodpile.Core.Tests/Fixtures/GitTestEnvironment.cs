using System.Runtime.CompilerServices;

namespace Woodpile.Core.Tests.Fixtures;

internal static class GitTestEnvironment
{
    [ModuleInitializer]
    internal static void IsolateGitConfig()
    {
        var emptyConfig = Path.Combine(Path.GetTempPath(), $"woodpile-test-gitconfig-{Environment.ProcessId}");
        File.WriteAllText(emptyConfig, string.Empty);

        Environment.SetEnvironmentVariable("GIT_CONFIG_NOSYSTEM", "1");
        Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", emptyConfig);
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { File.Delete(emptyConfig); } catch (IOException) { }
        };
    }
}
