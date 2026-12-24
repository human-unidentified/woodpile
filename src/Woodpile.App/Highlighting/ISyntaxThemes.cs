namespace Woodpile.App.Highlighting;

public interface ISyntaxThemes
{
    IReadOnlyList<string> Names { get; }

    /// <summary>Null for an unknown name or a theme that does not load.</summary>
    ISyntaxTheme? Load(string name);
}
