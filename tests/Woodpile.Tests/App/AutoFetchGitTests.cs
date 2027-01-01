using System.Net;
using System.Net.Sockets;
using System.Text;
using Woodpile.App.ViewModels;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class AutoFetchGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly AutoFetchCoordinator _coordinator = new();

    public void Dispose() => _repo.Dispose();

    [Fact]
    public async Task Run_WithAMissingRemote_KeepsTheErrorUntilAFetchSucceeds()
    {
        _repo.Run("remote", "add", "origin", Path.Combine(_repo.RepoPath, "missing"));
        var session = await RepoSession.OpenAsync(_repo.Runner, _repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var state = _coordinator.StateOf(session.CommonDir);

        await AutoFetch.RunAsync(session, _coordinator);
        Assert.Equal(AutoFetchErrorKind.Other, state.LastError);

        _repo.Run("remote", "set-url", "origin", _repo.RepoPath);
        await AutoFetch.RunAsync(session, _coordinator);
        Assert.False(state.HasFailed);
    }

    [Fact]
    public async Task Run_AfterASignInError_DoesNotTryAgain()
    {
        var calls = Path.Combine(_repo.RepoPath, ".git", "ssh-calls");
        var script = Path.Combine(_repo.RepoPath, ".git", "fake-ssh.sh");
        File.WriteAllText(
            script,
            $"echo \"$WOODPILE_ASKPASS_MODE\" >> '{calls.Replace('\\', '/')}'\necho 'Permission denied (publickey).' >&2\nexit 255\n");
        _repo.Run("config", "core.sshCommand", $"sh '{script.Replace('\\', '/')}'");
        _repo.Run("config", "ssh.variant", "simple");
        _repo.Run("remote", "add", "origin", "ssh://host.invalid/repo");
        var askPass = new AskPass("unused", "unused", "unused");
        var runner = new GitRunner(_repo.Runner.ExecutablePath, askPass: askPass);
        var session = await RepoSession.OpenAsync(runner, _repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

        await AutoFetch.RunAsync(session, _coordinator);
        await AutoFetch.RunAsync(session, _coordinator);

        Assert.True(_coordinator.StateOf(session.CommonDir).IsPausedByAuth);
        Assert.Equal(["deny"], File.ReadAllLines(calls));
    }

    [Theory]
    [InlineData("http://host.invalid/repo")]
    [InlineData("https://host.invalid/repo")]
    public async Task Run_BehindAProxyThatRefusesThePassword_IsASignInError(string url)
    {
        using var proxy = new TcpListener(IPAddress.Loopback, 0);
        proxy.Start();
        var serving = RefuseAllAsync(proxy);
        _repo.Run("config", "http.proxy", $"http://bob:old@127.0.0.1:{((IPEndPoint)proxy.LocalEndpoint).Port}");
        _repo.Run("config", "credential.helper", string.Empty);
        _repo.Run("remote", "add", "origin", url);
        var session = await RepoSession.OpenAsync(_repo.Runner, _repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

        await AutoFetch.RunAsync(session, _coordinator);
        proxy.Stop();
        await serving;

        Assert.True(_coordinator.StateOf(session.CommonDir).IsPausedByAuth);
    }

    private static async Task RefuseAllAsync(TcpListener proxy)
    {
        try
        {
            while (true)
            {
                using var client = await proxy.AcceptTcpClientAsync();
                var stream = client.GetStream();
                using var reader = new StreamReader(stream);
                while (await reader.ReadLineAsync() is { Length: > 0 })
                {
                }

                await stream.WriteAsync(Encoding.ASCII.GetBytes(
                    "HTTP/1.1 407 Proxy Authentication Required\r\nProxy-Authenticate: Basic realm=\"test\"\r\n"
                    + "Content-Length: 0\r\nConnection: close\r\n\r\n"));
            }
        }
        catch (Exception exception) when (exception is IOException or SocketException or ObjectDisposedException)
        {
        }
    }

    [Fact]
    public async Task Run_StoppedByACommandOfTheUser_IsNoError()
    {
        _repo.Run("remote", "add", "origin", "ssh://host.invalid/repo");
        var started = Path.Combine(_repo.RepoPath, ".git", "ssh-started");
        _repo.Run("config", "core.sshCommand", ": > .git/ssh-started; sleep 30 #");
        _repo.Run("config", "ssh.variant", "simple");
        var session = await RepoSession.OpenAsync(_repo.Runner, _repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

        var fetch = AutoFetch.RunAsync(session, _coordinator);
        while (!File.Exists(started))
        {
            Assert.False(fetch.IsCompleted, "The fetch ended before ssh started.");
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        _coordinator.CancelRunning(session.CommonDir);
        await fetch.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);

        Assert.False(_coordinator.StateOf(session.CommonDir).HasFailed);
    }
}
