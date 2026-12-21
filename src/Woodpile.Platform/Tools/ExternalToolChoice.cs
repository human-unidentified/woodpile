namespace Woodpile.Platform.Tools;

/// <summary>
/// The tool the user picked. <see cref="ToolId"/> is empty when no tool is set, a catalog id, or <see cref="ExternalToolCatalog.CustomId"/>.
/// <see cref="Arguments"/> is used only for a custom tool. A catalog tool brings its own arguments.
/// </summary>
public sealed record ExternalToolChoice(string ToolId, string Path, string Arguments)
{
    public static ExternalToolChoice None { get; } = new(string.Empty, string.Empty, string.Empty);

    public bool IsConfigured => ToolId.Length > 0;
}
