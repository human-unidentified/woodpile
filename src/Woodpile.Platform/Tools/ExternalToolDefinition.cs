namespace Woodpile.Platform.Tools;

/// <param name="Executable">File name without extension. Looked up in <see cref="KnownFolders"/> first, then in PATH.</param>
/// <param name="KnownFolders">Install folders to try. Use the placeholders {ProgramFiles}, {ProgramFilesX86} and {LocalAppData}.</param>
public sealed record ExternalToolDefinition(
    string Id,
    string Name,
    string Executable,
    IReadOnlyList<string> KnownFolders,
    string DiffArguments,
    string MergeArguments)
{
    public string ArgumentsFor(ExternalToolKind kind) => kind == ExternalToolKind.Diff ? DiffArguments : MergeArguments;
}
