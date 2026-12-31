using System.Text;
using Woodpile.Git.Ops;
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

    internal static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            var copy = Path.Combine(target, Path.GetFileName(file));
            File.Copy(file, copy, overwrite: true);
            // Git for Windows keeps the creation time in the index. With the same value the copy is clean.
            // Git objects are read-only and are not in the index.
            if (OperatingSystem.IsWindows() && !File.GetAttributes(copy).HasFlag(FileAttributes.ReadOnly))
            {
                File.SetCreationTimeUtc(copy, File.GetCreationTimeUtc(file));
            }
        }

        foreach (var directory in Directory.EnumerateDirectories(source))
        {
            CopyDirectory(directory, Path.Combine(target, Path.GetFileName(directory)));
        }
    }

    /// <summary>Replaces this new repository with a copy of another one. See <c>SharedStart</c>.</summary>
    internal void CopyFrom(string sourcePath)
    {
        var gitDirectory = Path.Combine(RepoPath, ".git");
        if (Directory.EnumerateFileSystemEntries(RepoPath).Count() != 1
            || File.Exists(Path.Combine(gitDirectory, "index"))
            || File.ReadAllText(Path.Combine(gitDirectory, "config")) != File.ReadAllText(Path.Combine(Template.Value, "config")))
        {
            throw new InvalidOperationException("Only a new repository can get a start state: the copy replaces its files.");
        }

        CopyDirectory(sourcePath, RepoPath);
        // Other systems also compare the inode, which a copy cannot keep.
        if (!OperatingSystem.IsWindows() && File.Exists(Path.Combine(gitDirectory, "index")))
        {
            Run("update-index", "-q", "--refresh");
        }
    }

    public TempRepo()
    {
        Runner = new GitRunner(GitPath.Value) { CheckLimit = TimeSpan.FromMinutes(5) };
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

    /// <summary>The message of HEAD as the app reads it for an amend.</summary>
    public async Task<string> ReadHeadMessageAsync() =>
        (await new StoredMessageReader(Runner).ReadAsync(RepoPath, "HEAD")).Text;

    public void Dispose() => TestDirectory.Delete(RepoPath);
}
