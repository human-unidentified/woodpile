namespace Woodpile.Git.Running;

/// <summary>
/// The variables that tie git to one repository. git sets them for aliases and hooks. With them, git reads the
/// index and HEAD of that repository also in the folder of another one.
/// </summary>
public static class GitRepositoryVariables
{
    // "git rev-parse --local-env-vars" and GIT_NAMESPACE. Not here are the switches that work the same in every
    // repository: GIT_CONFIG_PARAMETERS, GIT_CONFIG_COUNT, GIT_NO_REPLACE_OBJECTS and GIT_REPLACE_REF_BASE.
    public static IReadOnlyList<string> Names { get; } =
    [
        "GIT_ALTERNATE_OBJECT_DIRECTORIES",
        "GIT_COMMON_DIR",
        "GIT_CONFIG",
        "GIT_DIR",
        "GIT_GRAFT_FILE",
        "GIT_IMPLICIT_WORK_TREE",
        "GIT_INDEX_FILE",
        "GIT_NAMESPACE",
        "GIT_OBJECT_DIRECTORY",
        "GIT_PREFIX",
        "GIT_SHALLOW_FILE",
        "GIT_WORK_TREE",
    ];

    private static readonly string[] HookAuthorNames = ["GIT_AUTHOR_NAME", "GIT_AUTHOR_EMAIL", "GIT_AUTHOR_DATE"];

    // git sets the three author variables and GIT_INDEX_FILE for the hooks of "git commit". A hook that starts
    // Woodpile must not pass the author of that commit, with its date, to new commits in other repositories.
    // The other combinations come from the user, so they stay. GIT_COMMITTER_* is not set by git for hooks and
    // also stays. Read GIT_INDEX_FILE here, before RemoveFromThisProcess removes it.
    internal static IReadOnlyList<string> NamesToRemove(Func<string, string?> getEnvironmentVariable)
    {
        ArgumentNullException.ThrowIfNull(getEnvironmentVariable);

        var fromHook = getEnvironmentVariable("GIT_INDEX_FILE") is not null
            && HookAuthorNames.All(name => getEnvironmentVariable(name) is not null);
        return fromHook ? Names.Concat(HookAuthorNames).ToArray() : Names;
    }

    // The whole process, so external tools, editors and the terminal do not get them either.
    public static void RemoveFromThisProcess()
    {
        foreach (var name in NamesToRemove(Environment.GetEnvironmentVariable))
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    /// <summary>
    /// Git sets GIT_EDITOR to ":" for the hooks of a commit with a message. A hook can start Woodpile, whose
    /// terminal and editors must get the user's editor, not this marker. Any other value is the user's choice.
    /// </summary>
    public static void RemoveHookEditorMarkerFromThisProcess()
    {
        if (IsHookEditorMarker(Environment.GetEnvironmentVariable("GIT_EDITOR")))
        {
            Environment.SetEnvironmentVariable("GIT_EDITOR", null);
        }
    }

    internal static bool IsHookEditorMarker(string? value) => string.Equals(value, ":", StringComparison.Ordinal);
}
