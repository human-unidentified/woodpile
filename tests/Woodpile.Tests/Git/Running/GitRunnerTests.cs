using System.Runtime.CompilerServices;
using System.Text;
using Woodpile.Git.Running;

using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Running;

[Trait("Category", "Integration")]
public sealed class GitRunnerTests : IDisposable
{
    private readonly string _tempDirectory;
    private readonly GitRunner _runner;

    public GitRunnerTests()
    {
        var location = new GitLocator().LocateAsync().GetAwaiter().GetResult();
        _runner = new GitRunner(location.ExecutablePath);
        _tempDirectory = Directory.CreateTempSubdirectory("woodpile-gitrunner-").FullName;
    }

    [Fact]
    public async Task RunAsync_Success_ReturnsOutputAndLogsCommand()
    {
        await _runner.RunAsync(_tempDirectory, ["init", "--quiet"], cancellationToken: TestContext.Current.CancellationToken);
        var log = new MemoryCommandLog();
        var runner = new GitRunner(_runner.ExecutablePath, log);

        var result = await runner.RunAsync(_tempDirectory, ["rev-parse", "--is-inside-work-tree"], new GitOptions { BackgroundRead = true }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("true", result.StandardOutput.Trim());
        Assert.Empty(result.StandardError);
        var entry = Assert.Single(log.Entries);
        Assert.Equal(0, entry.ExitCode);
        Assert.Equal(_tempDirectory, entry.WorkingDirectory);
        Assert.Contains("rev-parse", entry.Arguments);
        Assert.Contains("-c", entry.Arguments);
        Assert.True(entry.Duration > TimeSpan.Zero);
    }

    [Fact]
    public async Task RunAsync_ProcessThatCannotStart_IsLogged()
    {
        var log = new MemoryCommandLog();
        var runner = new GitRunner(Path.Combine(_tempDirectory, "no-git"), log);

        var error = await Assert.ThrowsAsync<System.ComponentModel.Win32Exception>(
            () => runner.RunAsync(_tempDirectory, ["status"], cancellationToken: TestContext.Current.CancellationToken));

        var entry = Assert.Single(log.Entries);
        Assert.Equal((null, error.Message), (entry.ExitCode, entry.Error));
    }

    [Fact]
    public async Task RunAsync_NonZeroExit_ThrowsGitExceptionWithStderrAndExitCode()
    {
        await _runner.RunAsync(_tempDirectory, ["init", "--quiet"], cancellationToken: TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<GitException>(() =>
            _runner.RunAsync(_tempDirectory, ["rev-parse", "--verify", "missing-ref"], cancellationToken: TestContext.Current.CancellationToken));

        Assert.NotEqual(0, exception.ExitCode);
        Assert.Contains("fatal", exception.StandardError, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("rev-parse", string.Join(' ', exception.Arguments));
        Assert.Equal(_tempDirectory, exception.WorkingDirectory);
    }

    [Fact]
    public async Task RunAsync_NonZeroExit_CanReturnResultWhenErrorIsExpected()
    {
        await _runner.RunAsync(_tempDirectory, ["init", "--quiet"], cancellationToken: TestContext.Current.CancellationToken);

        var result = await _runner.RunAsync(_tempDirectory, ["rev-parse", "--verify", "missing-ref"], new GitOptions { ThrowOnError = false }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("fatal", result.StandardError, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RunAsync_WithStandardInput_SendsText()
    {
        var result = await _runner.RunAsync(_tempDirectory, ["hash-object", "--stdin"], new GitOptions { StandardInput = "hello" }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(40, result.StandardOutput.Trim().Length);
    }

    [Fact]
    public async Task RunAsync_HandlesCyrillicOutput()
    {
        await _runner.RunAsync(_tempDirectory, ["init", "--quiet"], cancellationToken: TestContext.Current.CancellationToken);
        await _runner.RunAsync(_tempDirectory, ["config", "--local", "user.name", "Иван Петров"], cancellationToken: TestContext.Current.CancellationToken);

        var result = await _runner.RunAsync(_tempDirectory, ["config", "--local", "--get", "user.name"], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("Иван Петров", result.StandardOutput.Trim());
    }

    [Fact]
    public async Task RunAsync_Cancellation_KillsLongRunningCommand()
    {
        await _runner.RunAsync(_tempDirectory, ["init", "--quiet"], cancellationToken: TestContext.Current.CancellationToken);
        var probe = new ShellPidProbe(_tempDirectory);
        using var cts = new CancellationTokenSource();

        var run = _runner.RunAsync(
            _tempDirectory,
            ["-c", ShellPidProbe.Alias("waittest", ShellPidProbe.Block), "waittest"],
            new GitOptions { KillOnCancel = true },
            cancellationToken: cts.Token);
        await probe.WaitForProcessAsync();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ShellPidProbe.WaitForEndAsync(run));
        await probe.WaitForExitAsync();
    }

    [Fact]
    public async Task RunAsync_WithOutputCallback_ReceivesOutput()
    {
        var chunks = new List<string>();
        var result = await _runner.RunAsync(_tempDirectory, ["--version"], onOutput: chunks.Add, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains(chunks, chunk => chunk.Contains("git version", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task RunAsync_WithOutputCallback_WritesCommandLineFirst()
    {
        var chunks = new List<string>();
        await _runner.RunAsync(_tempDirectory, ["--version"], onOutput: chunks.Add, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("$ git --version\n", chunks[0]);
    }

    [Fact]
    public async Task RunAsync_WithOutputCallback_WritesExitCodeOnFailure()
    {
        var chunks = new List<string>();
        var result = await _runner.RunAsync(_tempDirectory, ["rev-parse", "--verify", "no-such-ref"], new GitOptions { ThrowOnError = false }, chunks.Add, TestContext.Current.CancellationToken);

        Assert.NotEqual(0, result.ExitCode);
        Assert.Equal($"Exit code {result.ExitCode}\n", chunks[^1]);
    }

    [Fact]
    public async Task StreamAsync_SplitsBySeparatorAndHandlesCyrillic()
    {
        await _runner.RunAsync(_tempDirectory, ["init", "--quiet"], cancellationToken: TestContext.Current.CancellationToken);
        await _runner.RunAsync(_tempDirectory, ["config", "--local", "user.name", "Иван Петров"], cancellationToken: TestContext.Current.CancellationToken);
        await _runner.RunAsync(_tempDirectory, ["config", "--local", "user.email", "test@example.com"], cancellationToken: TestContext.Current.CancellationToken);
        File.WriteAllText(Path.Combine(_tempDirectory, "file.txt"), "hello");
        await _runner.RunAsync(_tempDirectory, ["add", "file.txt"], cancellationToken: TestContext.Current.CancellationToken);
        await _runner.RunAsync(_tempDirectory, ["commit", "-m", "Первый коммит"], cancellationToken: TestContext.Current.CancellationToken);

        var records = new List<string>();
        await foreach (var record in _runner.StreamAsync(_tempDirectory, ["log", "-z", "--format=%s"], '\0', new GitOptions { BackgroundRead = true }, TestContext.Current.CancellationToken))
        {
            records.Add(record);
        }

        Assert.Equal(["Первый коммит"], records);
    }

    [Fact]
    public async Task StreamAsync_WithStandardInput_SendsText()
    {
        var records = new List<string>();
        await foreach (var record in _runner.StreamAsync(_tempDirectory, ["hash-object", "--stdin"], '\0', new GitOptions { StandardInput = "hello" }, TestContext.Current.CancellationToken))
        {
            records.Add(record);
        }

        Assert.Contains(records, record => record.Trim().Length == 40);
    }

    [Fact]
    public async Task StreamAsync_NonZeroExit_ThrowsGitException()
    {
        await _runner.RunAsync(_tempDirectory, ["init", "--quiet"], cancellationToken: TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<GitException>(async () =>
        {
            await foreach (var _ in _runner.StreamAsync(_tempDirectory, ["log", "-z", "--format=%s"], '\0', cancellationToken: TestContext.Current.CancellationToken))
            {
            }
        });

        Assert.NotEqual(0, exception.ExitCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StreamAsync_StoppedBeforeTheEnd_LogsTheCommand(bool cancel)
    {
        await _runner.RunAsync(_tempDirectory, ["init", "--quiet"], cancellationToken: TestContext.Current.CancellationToken);
        var log = new MemoryCommandLog();
        var runner = new GitRunner(_runner.ExecutablePath, log);
        using var cancellation = new CancellationTokenSource();

        async Task ReadAsync()
        {
            await foreach (var _ in runner.StreamAsync(
                _tempDirectory,
                ["-c", "alias.slow=!echo first; sleep 5", "slow"],
                '\n',
                cancellationToken: cancellation.Token))
            {
                if (!cancel)
                {
                    break;
                }

                cancellation.Cancel();
            }
        }

        if (cancel)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(ReadAsync);
        }
        else
        {
            await ReadAsync();
        }

        var entry = Assert.Single(log.Entries);
        Assert.Null(entry.ExitCode);
        Assert.Equal("Cancelled", entry.Error);
        Assert.True(entry.IsNormalExit);
        Assert.Contains("slow", entry.Arguments);
    }

    [Fact]
    public async Task RunAsync_DefaultOptions_CancelAfterStart_RunsToEnd()
    {
        var probe = new ShellPidProbe(_tempDirectory);
        using var cancellation = new CancellationTokenSource();

        var run = _runner.RunAsync(
            _tempDirectory,
            ["-c", ShellPidProbe.Alias("slow", "exit 0"), "slow"],
            GitOptions.Default,
            cancellationToken: cancellation.Token);
        await probe.WaitForProcessAsync();
        await cancellation.CancelAsync();
        probe.Release();

        Assert.Equal(0, (await run).ExitCode);
    }

    [Fact]
    public async Task RunAsync_BackgroundRead_CancelAfterStart_Throws()
    {
        var probe = new ShellPidProbe(_tempDirectory);
        using var cancellation = new CancellationTokenSource();

        var run = _runner.RunAsync(
            _tempDirectory,
            ["-c", ShellPidProbe.Alias("slow", ShellPidProbe.Block), "slow"],
            new GitOptions { BackgroundRead = true },
            cancellationToken: cancellation.Token);
        await probe.WaitForProcessAsync();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ShellPidProbe.WaitForEndAsync(run));
    }

    [Fact]
    public async Task ReadPatchAsync_Success_ReturnsBytesAndLogsOnce()
    {
        await InitRepositoryAsync();
        var log = new MemoryCommandLog();
        var runner = new GitRunner(_runner.ExecutablePath, log);
        string[] arguments = ["show", "--no-show-signature", "--encoding=UTF-8", "--format=", "--patch", "HEAD"];
        using var budget = new PatchReadBudget();

        var bytes = (await runner.ReadPatchAsync(_tempDirectory, arguments, budget, cancellationToken: TestContext.Current.CancellationToken)).Output;

        var expected = await _runner.RunAsync(_tempDirectory, arguments, new GitOptions { BackgroundRead = true }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(Encoding.UTF8.GetBytes(expected.StandardOutput), bytes);
        Assert.Equal(bytes.Length, budget.UsedOutputBytes);
        var entry = Assert.Single(log.Entries);
        Assert.Equal(_runner.ExecutablePath, entry.ExecutablePath);
        Assert.Equal(_tempDirectory, entry.WorkingDirectory);
        Assert.Contains("show", entry.Arguments);
        Assert.Contains("core.quotepath=false", entry.Arguments);
        Assert.Contains("color.ui=false", entry.Arguments);
        Assert.Equal(0, entry.ExitCode);
        Assert.Null(entry.Error);
        Assert.True(entry.Duration > TimeSpan.Zero);
    }

    [Fact]
    public async Task ReadPatchAsync_NonZeroExit_ThrowsGitExceptionAndLogsOnce()
    {
        await InitRepositoryAsync();
        var log = new MemoryCommandLog();
        var runner = new GitRunner(_runner.ExecutablePath, log);
        using var budget = new PatchReadBudget();

        var exception = await Assert.ThrowsAsync<GitException>(
            () => runner.ReadPatchAsync(_tempDirectory, ["rev-parse", "--verify", "missing-ref"], budget, cancellationToken: TestContext.Current.CancellationToken));

        Assert.NotEqual(0, exception.ExitCode);
        Assert.Contains("fatal", exception.StandardError, StringComparison.OrdinalIgnoreCase);
        Assert.False(exception.StandardErrorTruncated);
        var entry = Assert.Single(log.Entries);
        Assert.Equal(exception.ExitCode, entry.ExitCode);
        Assert.Contains("fatal", entry.Error, StringComparison.OrdinalIgnoreCase);
        Assert.False(entry.IsNormalExit);
    }

    [Fact]
    public async Task ReadPatchAsync_BudgetLimit_StopsProcessAndLogsOnce()
    {
        await InitRepositoryAsync("line one\nline two\nline three\n");
        var log = new MemoryCommandLog();
        var runner = new GitRunner(_runner.ExecutablePath, log);
        using var budget = new PatchReadBudget(maxOutputBytes: 32, maxLineBytes: 4096);
        string[] arguments = ["show", "--no-show-signature", "--format=", "--patch", "HEAD"];

        await Assert.ThrowsAsync<PatchReadLimitException>(
            () => runner.ReadPatchAsync(_tempDirectory, arguments, budget, cancellationToken: TestContext.Current.CancellationToken));

        Assert.True(budget.IsExhausted);
        Assert.False(budget.IsTimedOut);
        var entry = Assert.Single(log.Entries);
        Assert.Null(entry.ExitCode);
        Assert.Equal("Diff input limit exceeded", entry.Error);
        Assert.Contains("show", entry.Arguments);
        Assert.True(entry.Duration >= TimeSpan.Zero);

        await Assert.ThrowsAsync<PatchReadLimitException>(
            () => runner.ReadPatchAsync(_tempDirectory, arguments, budget, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Single(log.Entries);
    }

    [Fact]
    public async Task ReadPatchAsync_Timeout_StopsProcessAndLogsOnce()
    {
        await InitRepositoryAsync();
        var log = new MemoryCommandLog();
        var runner = new GitRunner(_runner.ExecutablePath, log);
        using var budget = new PatchReadBudget();
        var markerPath = Path.Combine(_tempDirectory, "marker");
        var probe = new ShellPidProbe(_tempDirectory);
        string[] arguments = ["-c", ShellPidProbe.Alias("slow", $"{ShellPidProbe.Block}; echo done > marker"), "slow"];

        var read = runner.ReadPatchAsync(_tempDirectory, arguments, budget, cancellationToken: TestContext.Current.CancellationToken);
        await probe.WaitForProcessAsync();
        probe.Release();
        TimeOut(budget, null);

        await Assert.ThrowsAsync<PatchReadTimedOutException>(() => ShellPidProbe.WaitForEndAsync(read));

        Assert.True(budget.IsTimedOut);
        await probe.WaitForExitAsync();
        Assert.False(File.Exists(markerPath));
        var entry = Assert.Single(log.Entries);
        Assert.Null(entry.ExitCode);
        Assert.Equal("Diff timed out", entry.Error);
    }

    [Fact]
    public async Task ReadPatchAsync_CallerCancel_StopsProcessAndLogsCancelled()
    {
        await InitRepositoryAsync();
        var log = new MemoryCommandLog();
        var runner = new GitRunner(_runner.ExecutablePath, log);
        using var budget = new PatchReadBudget();
        using var cancellation = new CancellationTokenSource();
        var markerPath = Path.Combine(_tempDirectory, "marker");
        var probe = new ShellPidProbe(_tempDirectory);
        string[] arguments = ["-c", ShellPidProbe.Alias("slow", "echo first; sleep 10 && echo done > marker"), "slow"];

        var read = runner.ReadPatchAsync(_tempDirectory, arguments, budget, cancellationToken: cancellation.Token);
        await probe.WaitForProcessAsync();
        probe.Release();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
        await probe.WaitForExitAsync();
        Assert.False(File.Exists(markerPath));
        var entry = Assert.Single(log.Entries);
        Assert.Null(entry.ExitCode);
        Assert.Equal("Cancelled", entry.Error);
        Assert.True(entry.IsNormalExit);
    }

    [Fact]
    public async Task ReadPatchAsync_HugeStandardError_IsBoundedAndMarksTruncation()
    {
        await InitRepositoryAsync();
        var log = new MemoryCommandLog();
        var runner = new GitRunner(_runner.ExecutablePath, log);
        using var budget = new PatchReadBudget();
        string[] arguments = ["-c", "alias.big=!yes error | head -c 400000 >&2; exit 1", "big"];

        var exception = await Assert.ThrowsAsync<GitException>(
            () => runner.ReadPatchAsync(_tempDirectory, arguments, budget, cancellationToken: TestContext.Current.CancellationToken));

        Assert.True(exception.StandardErrorTruncated);
        Assert.Equal(256 * 1024, Encoding.UTF8.GetByteCount(exception.StandardError));
        var entry = Assert.Single(log.Entries);
        Assert.Equal(exception.ExitCode, entry.ExitCode);
        Assert.Contains("[stderr truncated]", entry.Error);
        Assert.True(Encoding.UTF8.GetByteCount(entry.Error!) < (300 * 1024));
    }

    [Fact]
    public async Task ReadPatchAsync_StartFailure_LogsOneFailedEntry()
    {
        await InitRepositoryAsync();
        var log = new MemoryCommandLog();
        var missing = Path.Combine(_tempDirectory, "missing-git");
        var runner = new GitRunner(missing, log);
        using var budget = new PatchReadBudget();

        var exception = await Assert.ThrowsAnyAsync<Exception>(
            () => runner.ReadPatchAsync(_tempDirectory, ["show", "HEAD"], budget, cancellationToken: TestContext.Current.CancellationToken));

        var entry = Assert.Single(log.Entries);
        Assert.Null(entry.ExitCode);
        Assert.Equal(exception.Message, entry.Error);
        Assert.Contains("show", entry.Arguments);
        Assert.Equal(_tempDirectory, entry.WorkingDirectory);
        Assert.DoesNotContain("diff --git", entry.Error);
    }

    private async Task InitRepositoryAsync(string content = "one\ntwo\nthree\n")
    {
        await _runner.RunAsync(_tempDirectory, ["init", "--quiet", "-b", "main"]);
        await _runner.RunAsync(_tempDirectory, ["config", "user.name", "Woodpile Test"]);
        await _runner.RunAsync(_tempDirectory, ["config", "user.email", "woodpile@example.invalid"]);
        File.WriteAllText(Path.Combine(_tempDirectory, "file.txt"), content);
        await _runner.RunAsync(_tempDirectory, ["add", "file.txt"]);
        await _runner.RunAsync(_tempDirectory, ["commit", "--quiet", "-m", "First"]);
    }

    public void Dispose() => TestDirectory.Delete(_tempDirectory);

    // The real timer can end before the shell starts.
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "OnTimeout")]
    private static extern void TimeOut(PatchReadBudget budget, object? state);
}
