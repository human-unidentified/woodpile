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

    // The whole process, so external tools, editors and the terminal do not get them either.
    public static void RemoveFromThisProcess()
    {
        foreach (var name in Names)
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }
}
