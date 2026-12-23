namespace Woodpile.Git.Running;

/// <summary>
/// The program that git and ssh start when they have a question for the user, and how it finds the window.
/// Not a record: a record would print the token in its text.
/// </summary>
public sealed class AskPass(string helperPath, string pipeName, string token)
{
    public const string PipeVariable = "WOODPILE_ASKPASS_PIPE";
    public const string TokenVariable = "WOODPILE_ASKPASS_TOKEN";
    public const string ModeVariable = "WOODPILE_ASKPASS_MODE";

    /// <summary>A token of one git command, so the window knows the questions that belong together.</summary>
    public const string CommandVariable = "WOODPILE_ASKPASS_COMMAND";

    /// <summary>In this mode the helper refuses every question at once.</summary>
    public const string DenyMode = "deny";

    private const string AskMode = "ask";

    /// <param name="environment">The variables of one git command, with those of the caller already in it.</param>
    internal void AddTo(Dictionary<string, string> environment, bool deny)
    {
        // Git takes GIT_ASKPASS, then core.askPass, then SSH_ASKPASS. Ours is only the last one, so an askpass
        // program of the user always wins. A value with our own path comes from a Woodpile that started this one.
        var usersAskPass = environment.TryGetValue("SSH_ASKPASS", out var value)
            ? value
            : Environment.GetEnvironmentVariable("SSH_ASKPASS");
        if (!string.IsNullOrEmpty(usersAskPass) && usersAskPass != helperPath)
        {
            return;
        }

        // The helper is also set in the deny mode: without it ssh can wait for the hidden console forever.
        environment["SSH_ASKPASS"] = helperPath;
        environment["SSH_ASKPASS_REQUIRE"] = "force";
        environment.TryAdd(ModeVariable, deny ? DenyMode : AskMode);
        if (environment[ModeVariable] != DenyMode)
        {
            environment[PipeVariable] = pipeName;
            environment[TokenVariable] = token;
            environment[CommandVariable] = Guid.NewGuid().ToString("N");
        }
    }
}
