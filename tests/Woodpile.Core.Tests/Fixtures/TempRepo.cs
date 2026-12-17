using System.Text;
using Woodpile.Core.Git;

namespace Woodpile.Core.Tests.Fixtures;

public sealed class TempRepo : IDisposable
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public TempRepo()
    {
        var location = new GitLocator().LocateAsync().GetAwaiter().GetResult();
        Runner = new GitRunner(location.ExecutablePath);
        RepoPath = Directory.CreateTempSubdirectory("woodpile-temprepo-").FullName;
        Run("init", "--quiet", "-b", "main");
        Run("config", "--local", "user.name", "Woodpile Test");
        Run("config", "--local", "user.email", "woodpile@example.invalid");
    }

    public string RepoPath { get; }

    public GitRunner Runner { get; }

    public void WriteFile(string relativePath, string content)
    {
        var fullPath = Path.Combine(RepoPath, relativePath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(fullPath, content, Utf8NoBom);
    }

    public void Commit(string message)
    {
        Run("add", "-A");
        Run("commit", "--quiet", "-m", message);
    }

    public void Branch(string name)
    {
        Run("branch", name);
    }

    public void Checkout(string name)
    {
        Run("checkout", "--quiet", name);
    }

    public GitResult Run(params string[] arguments) =>
        Runner.RunAsync(RepoPath, arguments).GetAwaiter().GetResult();

    public void Dispose()
    {
        if (!Directory.Exists(RepoPath))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(RepoPath, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(RepoPath, recursive: true);
    }
}
