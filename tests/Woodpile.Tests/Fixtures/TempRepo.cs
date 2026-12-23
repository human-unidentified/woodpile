using System.Text;
using Woodpile.Git.Running;

namespace Woodpile.Tests.Fixtures;

public sealed class TempRepo : IDisposable
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private static readonly Lazy<string> GitPath = new(
        () => new GitLocator().LocateAsync().GetAwaiter().GetResult().ExecutablePath);

    // "git init" runs once per test run. Each TempRepo copies its result, which starts no process.
    private static readonly Lazy<string> Template = new(CreateTemplate);

    private static string CreateTemplate()
    {
        var path = Directory.CreateTempSubdirectory("woodpile-template-").FullName;
        new GitRunner(GitPath.Value).RunAsync(path, ["init", "--quiet", "-b", "main"]).GetAwaiter().GetResult();
        var gitDirectory = Path.Combine(path, ".git");
        File.AppendAllText(
            Path.Combine(gitDirectory, "config"),
            "[user]\n\tname = Woodpile Test\n\temail = woodpile@example.invalid\n");
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { Directory.Delete(path, recursive: true); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        };
        return gitDirectory;
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        }

        foreach (var directory in Directory.EnumerateDirectories(source))
        {
            CopyDirectory(directory, Path.Combine(target, Path.GetFileName(directory)));
        }
    }

    public TempRepo()
    {
        Runner = new GitRunner(GitPath.Value);
        RepoPath = Directory.CreateTempSubdirectory("woodpile-temprepo-").FullName;
        CopyDirectory(Template.Value, Path.Combine(RepoPath, ".git"));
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

    public void Dispose() => TestDirectory.Delete(RepoPath);
}
