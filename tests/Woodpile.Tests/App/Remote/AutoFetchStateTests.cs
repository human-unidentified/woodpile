using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class AutoFetchStateTests
{
    private static readonly DateTime Now = new(2026, 1, 2, 14, 5, 0);

    [Theory]
    [InlineData("git@github.com: Permission denied (publickey).\nfatal: Could not read from remote repository.", AutoFetchErrorKind.Authentication)]
    [InlineData("Host key verification failed.\nfatal: Could not read from remote repository.", AutoFetchErrorKind.Authentication)]
    [InlineData("fatal: Authentication failed for 'https://example.invalid/'", AutoFetchErrorKind.Authentication)]
    [InlineData("fatal: could not read Username for 'https://example.invalid': terminal prompts disabled", AutoFetchErrorKind.Authentication)]
    [InlineData("fatal: unable to access 'https://example.invalid/': The requested URL returned error: 403", AutoFetchErrorKind.Authentication)]
    [InlineData("fatal: unable to access 'http://example.invalid/': The requested URL returned error: 407", AutoFetchErrorKind.Authentication)]
    [InlineData("fatal: unable to access 'https://example.invalid/': CONNECT tunnel failed, response 407", AutoFetchErrorKind.Authentication)]
    [InlineData("remote: HTTP Basic: Access denied", AutoFetchErrorKind.Authentication)]
    [InlineData("FATAL ERROR: No supported authentication methods available (server sent: publickey)", AutoFetchErrorKind.Authentication)]
    [InlineData("error: cannot open '.git/FETCH_HEAD': Permission denied", AutoFetchErrorKind.Other)]
    [InlineData("error: unable to create file a.txt: Access denied", AutoFetchErrorKind.Other)]
    [InlineData("fatal: unable to access 'https://example.invalid/': Could not resolve host: example.invalid", AutoFetchErrorKind.Network)]
    [InlineData("ssh: Could not resolve hostname example.invalid: No such host is known.", AutoFetchErrorKind.Network)]
    [InlineData("ssh: connect to host example.invalid port 22: Connection timed out", AutoFetchErrorKind.Network)]
    [InlineData("fatal: 'D:/gone' does not appear to be a git repository", AutoFetchErrorKind.Other)]
    [InlineData("", AutoFetchErrorKind.Other)]
    public void FindKind_ReadsTheErrorOfGitAndSsh(string standardError, AutoFetchErrorKind kind) =>
        Assert.Equal(kind, AutoFetchState.FindKind(standardError));

    [Theory]
    [InlineData(AutoFetchErrorKind.Authentication, true)]
    [InlineData(AutoFetchErrorKind.Network, false)]
    [InlineData(AutoFetchErrorKind.Other, false)]
    public void Fail_PausesOnlyAfterASignInError(AutoFetchErrorKind kind, bool paused)
    {
        var state = new AutoFetchState();

        state.Fail(kind, Now);

        Assert.True(state.HasFailed);
        Assert.Equal(Now, state.FailedAt);
        Assert.Equal(paused, state.IsPausedByAuth);
        Assert.Equal(paused, state.Tooltip.EndsWith("Fetch all remotes to sign in.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ClearAfter_ClearsOnlyAfterASuccess()
    {
        var state = new AutoFetchState();
        state.Fail(AutoFetchErrorKind.Authentication, Now);

        Assert.Equal("failed", await state.ClearAfterAsync(Task.FromResult<string?>("failed"), allRemotes: true, Remotes(1)));
        Assert.True(state.IsPausedByAuth);

        Assert.Null(await state.ClearAfterAsync(Task.FromResult<string?>(null), allRemotes: true, Remotes(1)));
        Assert.False(state.HasFailed);
        Assert.False(state.IsPausedByAuth);
        Assert.Empty(state.Tooltip);
    }

    [Theory]
    [InlineData(AutoFetchErrorKind.Authentication, true, 2, true)]
    [InlineData(AutoFetchErrorKind.Authentication, false, 1, true)]
    [InlineData(AutoFetchErrorKind.Authentication, false, 2, false)]
    [InlineData(AutoFetchErrorKind.Network, false, 2, true)]
    public async Task ClearAfter_ASignInError_NeedsEveryRemote(AutoFetchErrorKind error, bool allRemotes, int remotes, bool cleared)
    {
        var state = new AutoFetchState();
        state.Fail(error, Now);

        await state.ClearAfterAsync(Task.FromResult<string?>(null), allRemotes, Remotes(remotes));

        Assert.Equal(!cleared, state.HasFailed);
    }

    private static Func<Task<int>> Remotes(int count) => () => Task.FromResult(count);
}
