namespace Woodpile.App.Highlighting;

/// <param name="Name">The name in settings.json and in <see cref="ISyntaxThemes"/>.</param>
/// <param name="Label">The name that the user sees.</param>
public sealed record SyntaxThemeOption(string Name, string Label);
