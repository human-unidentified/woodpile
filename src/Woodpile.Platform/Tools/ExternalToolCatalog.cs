using Woodpile.Platform.Shell;

namespace Woodpile.Platform.Tools;

public static class ExternalToolCatalog
{
    public const string CustomId = "custom";
    public const string DefaultCustomDiffArguments = "$LOCAL $REMOTE";
    public const string DefaultCustomMergeArguments = "$BASE $LOCAL $REMOTE $MERGED";

    private static readonly string[] WindowsExecutableExtensions = [".exe", ".cmd", ".bat", ".com"];

    // Arguments follow the built-in tool definitions of git (git difftool and git mergetool).
    public static IReadOnlyList<ExternalToolDefinition> Tools { get; } =
    [
        new("winmerge", "WinMerge", "WinMergeU", ["{ProgramFiles}\\WinMerge", "{ProgramFilesX86}\\WinMerge", "{LocalAppData}\\Programs\\WinMerge"],
            "-e -u -dl Local -dr Remote $LOCAL $REMOTE",
            "-e -u -dl Local -dr Remote $LOCAL $REMOTE $MERGED"),
        new("kdiff3", "KDiff3", "kdiff3", ["{ProgramFiles}\\KDiff3", "{ProgramFilesX86}\\KDiff3"],
            "$LOCAL $REMOTE",
            "--auto -o $MERGED $BASE $LOCAL $REMOTE"),
        new("beyondcompare", "Beyond Compare", "BComp", ["{ProgramFiles}\\Beyond Compare 5", "{ProgramFiles}\\Beyond Compare 4", "{ProgramFilesX86}\\Beyond Compare 4"],
            "$LOCAL $REMOTE",
            "$LOCAL $REMOTE $BASE $MERGED"),
        new("p4merge", "P4Merge", "p4merge", ["{ProgramFiles}\\Perforce"],
            "$LOCAL $REMOTE",
            "$BASE $LOCAL $REMOTE $MERGED"),
        new("vscode", "Visual Studio Code", "code", ["{LocalAppData}\\Programs\\Microsoft VS Code\\bin", "{ProgramFiles}\\Microsoft VS Code\\bin"],
            "--wait --diff $LOCAL $REMOTE",
            "--wait --merge $REMOTE $LOCAL $BASE $MERGED"),
        new("meld", "Meld", "meld", ["{ProgramFiles}\\Meld", "{ProgramFilesX86}\\Meld"],
            "$LOCAL $REMOTE",
            "--output $MERGED $LOCAL $BASE $REMOTE"),
    ];

    public static ExternalToolDefinition? Find(string? id) =>
        Tools.FirstOrDefault(tool => string.Equals(tool.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Returns the program and the argument template for <paramref name="choice"/>.
    /// Returns null with <paramref name="error"/> set when the tool is not set, has no program, or cannot be found.
    /// </summary>
    public static ResolvedTool? Resolve(
        ExternalToolChoice choice,
        ExternalToolKind kind,
        IEnvironment environment,
        IFileSystem fileSystem,
        out string error)
    {
        error = string.Empty;
        if (!choice.IsConfigured)
        {
            error = kind == ExternalToolKind.Diff
                ? "No external diff tool is set. Choose one in Settings."
                : "No merge tool is set. Choose one in Settings.";
            return null;
        }

        var definition = Find(choice.ToolId);
        var isCustom = definition is null;
        var template = isCustom ? choice.Arguments : definition!.ArgumentsFor(kind);
        if (isCustom && string.IsNullOrWhiteSpace(template))
        {
            template = kind == ExternalToolKind.Diff ? DefaultCustomDiffArguments : DefaultCustomMergeArguments;
        }

        var configuredPath = choice.Path.Trim();

        if (isCustom && configuredPath.Length == 0)
        {
            error = "The custom tool has no program. Set its path in Settings.";
            return null;
        }

        if (configuredPath.Length > 0)
        {
            var found = FindProgram(configuredPath, [], environment, fileSystem);
            if (found is null)
            {
                error = $"The program \"{configuredPath}\" was not found. Check the path in Settings.";
                return null;
            }

            return new ResolvedTool(found, template);
        }

        var program = FindProgram(definition!.Executable, ExpandFolders(definition.KnownFolders, environment), environment, fileSystem);
        if (program is null)
        {
            error = $"{definition.Name} was not found. Set its path in Settings.";
            return null;
        }

        return new ResolvedTool(program, template);
    }

    private static string? FindProgram(
        string nameOrPath,
        IReadOnlyList<string> extraFolders,
        IEnvironment environment,
        IFileSystem fileSystem)
    {
        if (Path.IsPathRooted(nameOrPath))
        {
            return fileSystem.FileExists(nameOrPath) ? nameOrPath : null;
        }

        var extensions = environment.IsWindows ? WindowsExecutableExtensions : [string.Empty];
        foreach (var directory in extraFolders.Concat(environment.GetPathDirectories()))
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                continue;
            }

            foreach (var extension in extensions)
            {
                var candidate = Path.Combine(directory, nameOrPath + extension);
                if (fileSystem.FileExists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private static List<string> ExpandFolders(IReadOnlyList<string> templates, IEnvironment environment)
    {
        var folders = new List<string>();
        if (!environment.IsWindows)
        {
            return folders;
        }

        foreach (var template in templates)
        {
            folders.Add(template
                .Replace("{ProgramFiles}", environment.GetEnvironmentVariable("ProgramFiles") ?? string.Empty, StringComparison.Ordinal)
                .Replace("{ProgramFilesX86}", environment.GetEnvironmentVariable("ProgramFiles(x86)") ?? string.Empty, StringComparison.Ordinal)
                .Replace("{LocalAppData}", environment.GetEnvironmentVariable("LOCALAPPDATA") ?? string.Empty, StringComparison.Ordinal));
        }

        return folders.Where(folder => Path.IsPathRooted(folder)).ToList();
    }
}
