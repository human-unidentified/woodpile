using System.IO.Pipes;
using System.Runtime.InteropServices;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Running;

[CollectionDefinition(nameof(GitRunnerStandardInputTests), DisableParallelization = true)]
[Collection(nameof(GitRunnerStandardInputTests))]
[Trait("Category", "Integration")]
public sealed class GitRunnerStandardInputTests
{
    private const string EmptyBlob = "e69de29bb2d1d6434b8b29ae775ad8c2e48c5391";

    private static readonly string[] HashStandardInput = ["hash-object", "--stdin"];

    private static readonly GitOptions KillOnTimeout = new() { KillOnCancel = true };

    [Fact]
    public async Task RunAsync_WithoutStandardInput_GivesEndOfFile()
    {
        using var repo = new TempRepo();
        using var openInput = new OpenStandardInput();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var result = await repo.Runner.RunAsync(repo.RepoPath, HashStandardInput, KillOnTimeout, cancellationToken: timeout.Token);

        Assert.Equal(EmptyBlob, result.StandardOutput.Trim());
    }

    [Fact]
    public async Task StreamAsync_WithoutStandardInput_GivesEndOfFile()
    {
        using var repo = new TempRepo();
        using var openInput = new OpenStandardInput();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var lines = new List<string>();
        await foreach (var line in repo.Runner.StreamAsync(repo.RepoPath, HashStandardInput, '\n', KillOnTimeout, cancellationToken: timeout.Token))
        {
            lines.Add(line);
        }

        Assert.Equal([EmptyBlob], lines);
    }

    [Fact]
    public async Task RunToStreamAsync_WithoutStandardInput_GivesEndOfFile()
    {
        using var repo = new TempRepo();
        using var openInput = new OpenStandardInput();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var output = new MemoryStream();

        await repo.Runner.RunToStreamAsync(repo.RepoPath, HashStandardInput, output, KillOnTimeout, timeout.Token);

        Assert.Equal(EmptyBlob, System.Text.Encoding.ASCII.GetString(output.ToArray()).Trim());
    }

    [Fact]
    public async Task Commit_WithAHookThatReadsStandardInput_Ends()
    {
        using var repo = new TempRepo();
        using var openInput = new OpenStandardInput();
        var hook = Path.Combine(repo.RepoPath, ".git", "hooks", "pre-commit");
        File.WriteAllText(hook, "#!/bin/sh\nread x\nexit 0\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        repo.WriteFile("file.txt", "a\n");
        repo.Run("add", "file.txt");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        await new CommitOps(repo.Runner).CommitAsync(repo.RepoPath, "Base", amend: false, cancellationToken: timeout.Token);

        Assert.Equal("Base", repo.Run("log", "--format=%s").StandardOutput.Trim());
    }

    // The test host can give its children a stdin that is already closed. The app has no console, so
    // git there gets a stdin that never ends. An open pipe as the host stdin has the same effect.
    private sealed class OpenStandardInput : IDisposable
    {
        private const int StandardInputHandle = -10;

        private readonly AnonymousPipeServerStream? _pipe;
        private readonly IntPtr _previous;

        public OpenStandardInput()
        {
            if (!OperatingSystem.IsWindows())
            {
                return;
            }

            _pipe = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
            _previous = GetStdHandle(StandardInputHandle);
            SetStdHandle(StandardInputHandle, _pipe.ClientSafePipeHandle.DangerousGetHandle());
        }

        public void Dispose()
        {
            if (_pipe is null)
            {
                return;
            }

            SetStdHandle(StandardInputHandle, _previous);
            _pipe.DisposeLocalCopyOfClientHandle();
            _pipe.Dispose();
        }

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetStdHandle(int handle);

        [DllImport("kernel32.dll")]
        private static extern bool SetStdHandle(int handle, IntPtr value);
    }
}
