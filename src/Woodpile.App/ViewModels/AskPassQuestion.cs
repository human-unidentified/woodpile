using System.Globalization;
using System.Text;

namespace Woodpile.App.ViewModels;

/// <summary>A question of git or ssh, and the words of its dialog.</summary>
public sealed record AskPassQuestion(AskPassKind Kind, string Text, string Repository)
{
    public string Title => Kind switch
    {
        AskPassKind.Username or AskPassKind.Password => $"Sign in: {Repository}",
        AskPassKind.Passphrase => $"Unlock SSH key: {Repository}",
        AskPassKind.HostKey => $"Unknown SSH host: {Repository}",
        _ => $"Question from git: {Repository}",
    };

    public string ConfirmText => Kind switch
    {
        AskPassKind.Username => "Continue",
        AskPassKind.Password => "Sign in",
        AskPassKind.Passphrase => "Unlock",
        AskPassKind.HostKey => "Trust host",
        _ => "Send",
    };

    /// <summary>An unknown question can ask for a secret, so its answer is hidden too.</summary>
    public bool IsSecret => Kind != AskPassKind.Username;

    public static AskPassQuestion Parse(string folder, string prompt)
    {
        var text = prompt.Trim().TrimEnd(':');
        return new AskPassQuestion(FindKind(text), ShowHidden(text), ShowHidden(FindRepository(folder)));
    }

    /// <summary>A control character or a right-to-left mark in a URL can make another host look like the real one.</summary>
    private static string ShowHidden(string text)
    {
        var shown = new StringBuilder(text.Length);
        foreach (var rune in text.Replace("\r\n", "\n").EnumerateRunes())
        {
            var hidden = rune.Value != '\n' && Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control
                or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
            shown.Append(hidden ? "\uFFFD" : rune.ToString());
        }

        return shown.ToString();
    }

    private static AskPassKind FindKind(string text)
    {
        // Only ssh itself writes these words at both ends. A server can put them in the middle of its own question.
        if ((text.StartsWith("The authenticity of host", StringComparison.Ordinal)
                || text.StartsWith("Warning: the", StringComparison.Ordinal))
            && (text.EndsWith("continue connecting (yes/no/[fingerprint])?", StringComparison.Ordinal)
                || text.EndsWith("continue connecting (yes/no)?", StringComparison.Ordinal)))
        {
            return AskPassKind.HostKey;
        }

        if (text.StartsWith("Username", StringComparison.OrdinalIgnoreCase))
        {
            return AskPassKind.Username;
        }

        if (text.StartsWith("Enter passphrase", StringComparison.OrdinalIgnoreCase))
        {
            return AskPassKind.Passphrase;
        }

        return text.Contains("password", StringComparison.OrdinalIgnoreCase) ? AskPassKind.Password : AskPassKind.Other;
    }

    private static string FindRepository(string folder)
    {
        var path = Path.TrimEndingDirectorySeparator(folder);
        if (Path.GetFileName(path) == ".git")
        {
            path = Path.GetDirectoryName(path) ?? path;
        }

        var name = Path.GetFileName(path);
        return name.Length > 0 ? name : path;
    }
}
