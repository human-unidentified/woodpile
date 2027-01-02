using System.Globalization;
using System.Text;

namespace Woodpile.App.ViewModels;

/// <summary>A question of git or ssh, and the words of its dialog.</summary>
public sealed record AskPassQuestion(AskPassKind Kind, string Text, string Repository)
{
    /// <summary>The folder of the repository, where git asked.</summary>
    public string Folder { get; init; } = string.Empty;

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
        var repository = FindRepositoryFolder(folder);
        return new AskPassQuestion(FindKind(text), ShowHidden(text), ShowHidden(FindName(repository))) { Folder = repository };
    }

    /// <summary>The name that the user gave the repository. Without one, the folder name stays.</summary>
    public AskPassQuestion WithRepositoryName(string? name) =>
        string.IsNullOrEmpty(name) ? this : this with { Repository = ShowHidden(name) };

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

    private static string FindRepositoryFolder(string folder)
    {
        var path = Path.TrimEndingDirectorySeparator(folder);
        return Path.GetFileName(path) == ".git" ? Path.GetDirectoryName(path) ?? path : path;
    }

    private static string FindName(string path)
    {
        var name = Path.GetFileName(path);
        return name.Length > 0 ? name : path;
    }
}
