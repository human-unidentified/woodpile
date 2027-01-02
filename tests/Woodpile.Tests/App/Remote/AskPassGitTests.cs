using System.Net;
using System.Net.Sockets;
using System.Text;
using Woodpile.App;
using Woodpile.App.ViewModels;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

/// <summary>Real git and the real Woodpile.exe as the helper. Only the dialog is replaced.</summary>
[Trait("Category", "Integration")]
public sealed class AskPassGitTests : IDisposable
{
    private const string CredentialRequest = "protocol=https\nhost=example.invalid\n\n";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);
    private static readonly string[] FillWithoutHelper = ["-c", "credential.helper=", "credential", "fill"];

    private readonly TempRepo _repo = new();
    private readonly List<AskPassQuestion> _questions = [];
    private readonly AskPassServer _server;
    private readonly GitRunner _runner;
    private Func<AskPassQuestion, CancellationToken, Task<string?>> _answer = (question, _) =>
        Task.FromResult<string?>(question.Kind == AskPassKind.Username ? "tester" : "пароль 1");

    public AskPassGitTests()
    {
        _server = new AskPassServer(AppExecutableLocator.Locate(), (question, token) =>
        {
            lock (_questions)
            {
                _questions.Add(question);
            }

            return _answer(question, token);
        });
        _runner = new GitRunner(_repo.Runner.ExecutablePath, askPass: _server.AskPass);
    }

    public void Dispose()
    {
        _server.Dispose();
        _repo.Dispose();
    }

    [Fact]
    public async Task Credential_WithoutACredentialHelper_AsksTheWindow()
    {
        var result = await _runner.RunAsync(_repo.RepoPath, FillWithoutHelper, new GitOptions { StandardInput = CredentialRequest }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains("username=tester\n", result.StandardOutput);
        Assert.Contains("password=пароль 1\n", result.StandardOutput);
        Assert.Equal([AskPassKind.Username, AskPassKind.Password], _questions.Select(question => question.Kind));
        Assert.Equal(Path.GetFileName(_repo.RepoPath), _questions[0].Repository);
    }

    [Fact]
    public async Task Credential_FromACredentialHelper_DoesNotAsk()
    {
        var result = await _runner.RunAsync(_repo.RepoPath, ["-c", "credential.helper=!f() { echo username=stored; echo password=stored; }; f", "credential", "fill"], new GitOptions { StandardInput = CredentialRequest }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains("username=stored\n", result.StandardOutput);
        Assert.Empty(_questions);
    }

    [Fact]
    public async Task Credential_Refused_FailsWithoutTheAnswerOfAnotherProgram()
    {
        _answer = (_, _) => Task.FromResult<string?>(null);

        await Assert.ThrowsAsync<GitException>(() => _runner.RunAsync(_repo.RepoPath, FillWithoutHelper, new GitOptions { StandardInput = CredentialRequest }, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Single(_questions);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Credential_InTheBackground_NeverAsks(bool backgroundRead)
    {
        var environment = new Dictionary<string, string> { [AskPass.ModeVariable] = AskPass.DenyMode };

        await Assert.ThrowsAsync<GitException>(() => _runner.RunAsync(_repo.RepoPath, FillWithoutHelper, new GitOptions
        {
            StandardInput = CredentialRequest,
            BackgroundRead = backgroundRead,
            AdditionalEnvironment = backgroundRead ? null : environment,
        }, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Empty(_questions);
    }

    [Theory]
    [InlineData("yes", true)]
    [InlineData(null, false)]
    public async Task Fetch_WithAnUnknownSshHost_AsksForTheHostKey(string? answer, bool fetched)
    {
        _repo.WriteFile("a.txt", "a");
        _repo.Commit("first");
        _answer = (_, _) => Task.FromResult(answer);

        var result = await _runner.RunAsync(_repo.RepoPath, ["fetch", $"ssh://host.invalid/{_repo.RepoPath.Replace('\\', '/').TrimStart('/')}"], FakeSsh(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(fetched == (result.ExitCode == 0), result.StandardError);
        Assert.True(_questions.Count == 1, result.StandardError);
        Assert.Equal(AskPassKind.HostKey, _questions[0].Kind);
    }

    [Fact]
    public async Task Fetch_Cancelled_ClosesTheQuestion()
    {
        var asked = new TaskCompletionSource();
        var closed = new TaskCompletionSource();
        _answer = async (_, token) =>
        {
            asked.SetResult();
            await using var registration = token.Register(closed.SetResult);
            await closed.Task;
            return null;
        };
        using var cancellation = new CancellationTokenSource();

        var fetch = _runner.RunAsync(
            _repo.RepoPath,
            ["fetch", "ssh://host.invalid/repo"],
            FakeSsh(),
            cancellationToken: cancellation.Token);
        await asked.Task.WaitAsync(Limit, TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fetch.WaitAsync(Limit, TestContext.Current.CancellationToken));
        await closed.Task.WaitAsync(Limit, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task TwoCommands_AskOneAfterAnother()
    {
        var open = 0;
        var most = 0;
        var waited = new List<bool>();
        var bothArrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _server.QuestionArrived = waits =>
        {
            lock (waited)
            {
                waited.Add(waits);
                if (waited.Count == 2)
                {
                    bothArrived.SetResult();
                }
            }
        };
        _answer = async (question, token) =>
        {
            most = Math.Max(most, Interlocked.Increment(ref open));
            // The first question stays open until the other command asks too.
            await bothArrived.Task.WaitAsync(Limit, token);
            Interlocked.Decrement(ref open);
            return "x";
        };

        await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => _runner.RunAsync(
            _repo.RepoPath,
            FillWithoutHelper,
            new GitOptions { StandardInput = CredentialRequest })));

        // Each command reports on its own thread, so the one that waits can report first.
        Assert.Single(waited.Take(2), waits => waits);
        Assert.Equal(1, most);
        Assert.Equal(4, _questions.Count);
    }

    [Theory]
    [InlineData("core.askPass", false)]
    [InlineData("core.askPass", true)]
    [InlineData("GIT_ASKPASS", false)]
    [InlineData("GIT_ASKPASS", true)]
    [InlineData("SSH_ASKPASS", false)]
    [InlineData("SSH_ASKPASS", true)]
    public async Task SignIn_WithAnAskPassOfTheUser_UsesIt(string setting, bool deny)
    {
        using var remote = new SignInRemote();
        var script = Path.Combine(_repo.RepoPath, ".git", "user-askpass.sh").Replace('\\', '/');
        File.WriteAllText(script, "#!/bin/sh\ncase \"$1\" in Username*) echo bob;; *) echo right;; esac\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        }

        var environment = new Dictionary<string, string>();
        if (setting == "core.askPass")
        {
            _repo.Run("config", setting, script);
        }
        else
        {
            environment[setting] = script;
        }

        await SignInAsync(remote, environment, deny);

        Assert.True(remote.SignedIn);
        Assert.Empty(_questions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SignIn_WithoutAnAskPassOfTheUser_AsksOurs(bool deny)
    {
        using var remote = new SignInRemote();
        _answer = (question, _) => Task.FromResult<string?>(question.Kind == AskPassKind.Username ? "bob" : "right");

        await SignInAsync(remote, [], deny);

        Assert.Equal(!deny, remote.SignedIn);
        Assert.Equal(deny ? 0 : 2, _questions.Count);
    }

    [Theory]
    [InlineData("askpass-of-the-user", false)]
    [InlineData("", true)]
    [InlineData(null, true)]
    public async Task Environment_HasOurVariablesOnlyWithoutAnAskPassOfTheUser(string? sshAskPass, bool ours)
    {
        var environment = new Dictionary<string, string>();
        if (sshAskPass is not null)
        {
            environment["SSH_ASKPASS"] = sshAskPass;
        }

        var result = await _runner.RunAsync(_repo.RepoPath, ["-c", "alias.environment=!env", "environment"], new GitOptions { AdditionalEnvironment = environment }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(ours, result.StandardOutput.Contains("SSH_ASKPASS_REQUIRE=force"));
        Assert.Equal(ours, result.StandardOutput.Contains("WOODPILE_ASKPASS_"));
        Assert.DoesNotContain("GIT_ASKPASS=", result.StandardOutput);
    }

    [Fact]
    public async Task Environment_WithOurOwnInheritedHelper_StillHasOurVariables()
    {
        // A Woodpile that our git started, for example from a hook, inherits SSH_ASKPASS.
        var result = await _runner.RunAsync(_repo.RepoPath, ["-c", "alias.environment=!env", "environment"], new GitOptions { AdditionalEnvironment = new Dictionary<string, string> { ["SSH_ASKPASS"] = AppExecutableLocator.Locate() } }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains("SSH_ASKPASS_REQUIRE=force", result.StandardOutput);
        Assert.Contains("WOODPILE_ASKPASS_PIPE=", result.StandardOutput);
    }

    [Fact]
    public async Task Question_Refused_StaysRefusedForTheSameCommand()
    {
        _answer = (_, _) => Task.FromResult<string?>(null);
        // As ssh does with a key phrase, the script asks three times.
        var options = FakeSsh("for try in 1 2 3; do \"$SSH_ASKPASS\" 'Enter passphrase for key x: ' && break; done\nexit 255\n");

        await _runner.RunAsync(_repo.RepoPath, ["fetch", "ssh://host.invalid/repo"], options, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Single(_questions);

        await _runner.RunAsync(_repo.RepoPath, ["fetch", "ssh://host.invalid/repo"], options, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(2, _questions.Count);
    }

    private async Task SignInAsync(SignInRemote remote, Dictionary<string, string> environment, bool deny)
    {
        if (deny)
        {
            environment[AskPass.ModeVariable] = AskPass.DenyMode;
        }

        await _runner.RunAsync(
            _repo.RepoPath,
            ["-c", "credential.helper=", "-c", "http.proxy=", "ls-remote", remote.Url],
            new GitOptions { ThrowOnError = false, AdditionalEnvironment = environment });
    }

    /// <summary>A script that asks as ssh does, then runs the server side of git on this computer.</summary>
    private GitOptions FakeSsh() => FakeSsh(
        "[ \"$SSH_ASKPASS_REQUIRE\" = force ] || exit 9\n"
        + "answer=$(\"$SSH_ASKPASS\" \"The authenticity of host 'host.invalid' can't be established.\n\"\\\n"
        + "\"Are you sure you want to continue connecting (yes/no/[fingerprint])? \") || exit 255\n"
        + "[ \"$answer\" = yes ] || exit 255\n"
        + "for last; do :; done\n"
        + "eval \"$(echo \"$last\" | sed \"s|'/\\([A-Za-z]:\\)|'\\1|\")\"\n");

    private GitOptions FakeSsh(string commands)
    {
        var script = Path.Combine(_repo.RepoPath, ".git", "fake-ssh.sh");
        File.WriteAllText(script, commands);
        return new GitOptions
        {
            ThrowOnError = false,
            KillOnCancel = true,
            AdditionalEnvironment = new Dictionary<string, string>
            {
                ["GIT_SSH_COMMAND"] = $"sh '{script.Replace('\\', '/')}'",
                ["GIT_SSH_VARIANT"] = "simple",
            },
        };
    }

    /// <summary>An HTTP server that knows one password. It answers 401 to everything else.</summary>
    private sealed class SignInRemote : IDisposable
    {
        private static readonly string Expected = Convert.ToBase64String(Encoding.ASCII.GetBytes("bob:right"));

        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

        public SignInRemote()
        {
            _listener.Start();
            _ = ServeAsync();
        }

        public string Url => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/repo";

        public bool SignedIn { get; private set; }

        public void Dispose() => _listener.Dispose();

        private async Task ServeAsync()
        {
            try
            {
                while (true)
                {
                    using var client = await _listener.AcceptTcpClientAsync();
                    var stream = client.GetStream();
                    using var reader = new StreamReader(stream);
                    var signedIn = false;
                    while (await reader.ReadLineAsync() is { Length: > 0 } line)
                    {
                        signedIn |= line.Contains(Expected, StringComparison.Ordinal);
                    }

                    SignedIn |= signedIn;
                    var status = signedIn
                        ? "404 Not Found"
                        : "401 Unauthorized\r\nWWW-Authenticate: Basic realm=\"test\"";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(
                        $"HTTP/1.1 {status}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));
                }
            }
            catch (Exception exception) when (exception is IOException or SocketException or ObjectDisposedException)
            {
            }
        }
    }
}
