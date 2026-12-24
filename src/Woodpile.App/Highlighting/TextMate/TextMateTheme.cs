using TextMateSharp.Themes;

namespace Woodpile.App.Highlighting.TextMate;

internal sealed class TextMateTheme(Theme theme) : ISyntaxTheme
{
    // The library caches its matches in the theme. The loader and the diff view both ask.
    private readonly object _gate = new();

    public SyntaxColor? ColorOf(IReadOnlyList<string> scopes)
    {
        lock (_gate)
        {
            return Find(scopes);
        }
    }

    private SyntaxColor? Find(IReadOnlyList<string> scopes)
    {
        // One scope per Match call: for a whole stack, the library puts an outer rule of the theme before
        // an inner rule of its base theme. Match also does not check the parent part of a selector, and the
        // library's own parse checks it wrong. This follows the TextMate rule, as VS Code does.
        var one = new string[1];
        for (var depth = scopes.Count - 1; depth >= 0; depth--)
        {
            one[0] = scopes[depth];
            foreach (var rule in theme.Match(one))
            {
                if (rule.scopeDepth > 0 && rule.foreground > 0 && SelectorMatches(scopes, depth, rule.parentScopes))
                {
                    return SyntaxColor.FromHex(theme.GetColor(rule.foreground));
                }
            }
        }

        return null;
    }

    /// <param name="selector">All parts of a selector with several parts, the own scope of the rule first.</param>
    private static bool SelectorMatches(IReadOnlyList<string> scopes, int depth, IReadOnlyList<string>? selector)
    {
        var next = 0;
        for (var i = depth; i >= 0 && next < selector?.Count; i--)
        {
            var part = selector[next];
            if (scopes[i].StartsWith(part, StringComparison.Ordinal) &&
                (scopes[i].Length == part.Length || scopes[i][part.Length] == '.'))
            {
                next++;
            }
        }

        return next == (selector?.Count ?? 0);
    }
}
