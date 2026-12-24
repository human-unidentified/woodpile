namespace Woodpile.App.Highlighting;

public interface ISyntaxTheme
{
    /// <summary>Null when the theme has no rule for the scopes: use the normal text color.</summary>
    SyntaxColor? ColorOf(IReadOnlyList<string> scopes);
}
