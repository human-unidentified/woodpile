using System.Text;
using Woodpile.Git.Running;

namespace Woodpile.Core.Tests.Fixtures;

public sealed class TempRepo : IDisposable
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private static readonly Lazy<string> GitPath = new(
        () => new GitLocator().LocateAsync().GetAwaiter().GetResult().ExecutablePath);

    public TempRepo()
    {
        Runner = new GitRunner(GitPath.Value);
        RepoPath = Directory.CreateTempSubdirectory("woodpile-temprepo-").FullName;
        Run("init", "--quiet", "-b", "main");
        File.AppendAllText(
            Path.Combine(RepoPath, ".git", "config"),
            "[user]\n\tname = Woodpile Test\n\temail = woodpile@example.invalid\n");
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

        // A watcher or a git process can hold a file for a moment. A leftover temp folder must not fail a test.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                Directory.Delete(RepoPath, recursive: true);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(50);
            }
        }
    }
}
