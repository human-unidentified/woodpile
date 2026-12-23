using System.Globalization;

namespace Woodpile.App.ViewModels;

/// <summary>The last auto-fetch error of one repository. All its worktree tabs share it. Change it on the UI thread.</summary>
public sealed class AutoFetchState : ViewModelBase
{
    private static readonly string[] AuthenticationErrors =
    [
        // The forms of ssh and of a server. A locked local file also says "Permission denied" or "Access denied".
        "permission denied (",
        "remote: access denied",
        "http basic: access denied",
        "no supported authentication methods",
        "authentication fail",
        "could not read username",
        "could not read password",
        "host key verification failed",
        "requested url returned error: 401",
        "requested url returned error: 403",
        // A proxy: git says one of these, by the protocol and the version of curl.
        "returned error: 407",
        "response 407",
        "code 407",
    ];

    private static readonly string[] NetworkErrors =
    [
        "could not resolve",
        "timed out",
        "failed to connect",
        "could not connect",
        "connection refused",
        "connection reset",
        "connection closed",
        "unreachable",
        "no route to host",
    ];

    public AutoFetchErrorKind? LastError { get; private set; }

    public DateTime FailedAt { get; private set; }

    public bool HasFailed => LastError is not null;

    /// <summary>A repeated wrong password can lock the account, so only the user ends the pause.</summary>
    public bool IsPausedByAuth => LastError == AutoFetchErrorKind.Authentication;

    public string Tooltip => LastError is not { } error
        ? string.Empty
        : string.Create(CultureInfo.CurrentCulture, $"{FailedAt:t}: ") + error switch
        {
            AutoFetchErrorKind.Authentication => "the remote did not accept the sign-in. Auto-fetch is paused. Fetch all remotes to sign in.",
            AutoFetchErrorKind.Network => "the remote did not answer. Auto-fetch tries again later.",
            _ => "git reported an error. Open the command log to see it. Auto-fetch tries again later.",
        };

    public static AutoFetchErrorKind FindKind(string standardError)
    {
        bool HasAny(string[] errors) => errors.Any(error => standardError.Contains(error, StringComparison.OrdinalIgnoreCase));

        return HasAny(AuthenticationErrors) ? AutoFetchErrorKind.Authentication
            : HasAny(NetworkErrors) ? AutoFetchErrorKind.Network
            : AutoFetchErrorKind.Other;
    }

    public void Fail(AutoFetchErrorKind error, DateTime now)
    {
        LastError = error;
        FailedAt = now;
        OnPropertyChanged(string.Empty);
    }

    public void Clear()
    {
        if (HasFailed)
        {
            LastError = null;
            OnPropertyChanged(string.Empty);
        }
    }

    /// <summary>
    /// Waits for a fetch or pull of the user. A null result means success. After a sign-in error, only a command
    /// that reached every remote ends the pause, because another remote can have the wrong password.
    /// </summary>
    public async Task<string?> ClearAfterAsync(Task<string?> command, bool allRemotes, Func<Task<int>> countRemotes)
    {
        var error = await command;
        if (error is null && (!IsPausedByAuth || allRemotes || await countRemotes() == 1))
        {
            Clear();
        }

        return error;
    }
}
