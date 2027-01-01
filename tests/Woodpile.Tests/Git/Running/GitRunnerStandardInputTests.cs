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

    // The amend of a damaged message reuses it with --no-edit, so git gets no standard input text.
    [Fact]
    public async Task Amend_HookThatReadsStandardInput_Ends()
    {
        using var repo = new TempRepo();
        repo.Run("config", "i18n.commitEncoding", "windows-1251");
        var messageFile = Path.Combine(repo.RepoPath, ".git", "cp1251.txt");
        File.WriteAllBytes(messageFile, [0xCF, 0xF0, 0x0A]);
        repo.Run("commit", "--allow-empty", "-F", messageFile);
        var hook = Path.Combine(repo.RepoPath, ".git", "hooks", "pre-commit");
        File.WriteAllText(hook, "#!/bin/sh\nread x\nexit 0\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var operations = new CommitOps(repo.Runner);
        var shown = await repo.ReadHeadMessageAsync();
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        repo.WriteFile("new.txt", "new");
        repo.Run("add", "new.txt");
        using var openInput = new OpenStandardInput();

        await operations.CommitAsync(repo.RepoPath, shown, amend: true, cancellationToken: TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.NotEqual(head, repo.Run("rev-parse", "HEAD").StandardOutput);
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
