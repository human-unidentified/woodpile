using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Woodpile.Git.Ops;

/// <summary>The built-in rules of the check before a commit. A repository cannot add or change a rule.</summary>
public static class CommitGuardRules
{
    public const string EnvFile = "env-file";
    public const string KeyFile = "key-file";
    public const string PrivateKey = "private-key";
    public const string Certificate = "certificate";
    public const string AwsAccessKey = "aws-access-key";
    public const string GitHubToken = "github-token";
    public const string SlackToken = "slack-token";
    public const string SecretAssignment = "secret-assignment";
    public const string LargeFile = "large-file";

    private const int MaxMatchesPerRule = 10;
    private const int MaxPemBlockLength = 16 * 1024;

    // NonBacktracking keeps the time linear for any file content.
    private const RegexOptions Options = RegexOptions.NonBacktracking | RegexOptions.CultureInvariant;

    private static readonly string[] EnvTemplates = [".example", ".sample", ".template", ".dist"];
    private static readonly string[] KeyNames = ["id_rsa", "id_dsa", "id_ecdsa", "id_ed25519"];
    private static readonly string[] KeyExtensions = [".pem", ".key", ".p12", ".pfx", ".jks", ".keystore"];
    private static readonly string[] Placeholders = ["example", "changeme", "placeholder", "dummy", "your", "xxxx", "****", "://", "${", "{{"];

    // Lowercase or camelCase words split by "/", "." or "-" name a route or a setting, for example "auth/refreshToken/v2".
    private static readonly Regex WordPath = new(
        @"^[a-z]+(?:[A-Z][a-z]+)*[0-9]{0,2}(?:[/.-][a-z]+(?:[A-Z][a-z]+)*[0-9]{0,2})+$", Options);

    // A hint is a plain string that each match holds. Without one, the regex does not run.
    private static readonly Rule[] SecretRules =
    [
        new(PrivateKey, ["PRIVATE KEY"], new Regex(
            @"-----BEGIN [A-Z0-9 ]{0,30}PRIVATE KEY(?: BLOCK)?-----(?:\s|\\r|\\n|[A-Za-z-]{2,20}: [^\r\n\\]*)*[A-Za-z0-9+/=]{16}", Options)),
        new(Certificate, ["BEGIN CERTIFICATE"], new Regex(
            @"-----BEGIN CERTIFICATE-----(?:\s|\\r|\\n)*[A-Za-z0-9+/=]{16}", Options)),
        new(AwsAccessKey, ["AKIA"], new Regex(@"\bAKIA[0-9A-Z]{16}\b", Options)),
        new(GitHubToken, ["ghp_", "gho_", "ghu_", "ghs_", "ghr_", "github_pat_"], new Regex(
            @"\b(?:gh[pousr]_[A-Za-z0-9]{36,}|github_pat_[A-Za-z0-9_]{60,})", Options)),
        new(SlackToken, ["xox"], new Regex(@"\bxox[abeoprs]-(?:[0-9]-)?[0-9]{6,}-[0-9A-Za-z-]{10,}", Options)),
        new(SecretAssignment, ["key", "secret", "token", "passw"], new Regex(
            @"(?:api[_-]?key|secret(?:[_-]?access)?(?:[_-]?key)?|token|passwd|password)[""']?\s*(?::=|=>|=|:)\s*[""']([^""'\s]{16,200})[""']",
            Options | RegexOptions.IgnoreCase)),
    ];

    public static string Title(string ruleId) => ruleId switch
    {
        EnvFile => "Environment file",
        KeyFile => "Key or keystore file",
        PrivateKey => "Private key",
        Certificate => "Certificate",
        AwsAccessKey => "AWS access key ID",
        GitHubToken => "GitHub token",
        SlackToken => "Slack token",
        SecretAssignment => "Password or secret",
        LargeFile => "Large file",
        _ => ruleId,
    };

    public static bool IsEnvFile(string path)
    {
        var name = FileName(path);
        return name.Equals(".env", StringComparison.OrdinalIgnoreCase)
            || (name.StartsWith(".env.", StringComparison.OrdinalIgnoreCase)
                && !EnvTemplates.Any(end => name.EndsWith(end, StringComparison.OrdinalIgnoreCase)));
    }

    public static bool IsKeyFile(string path)
    {
        var name = FileName(path);
        return KeyNames.Contains(name, StringComparer.OrdinalIgnoreCase)
            || KeyExtensions.Any(end => name.EndsWith(end, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A PEM file with no private key, for example a public key or a certificate.</summary>
    public static bool IsPublicPem(string text) =>
        text.Contains("-----BEGIN ", StringComparison.Ordinal) && !text.Contains("PRIVATE KEY", StringComparison.Ordinal);

    /// <param name="isKnown">A match that needs no warning. It does not count against the limit of one rule.</param>
    public static IEnumerable<CommitGuardMatch> FindSecrets(
        string text,
        Func<CommitGuardMatch, bool>? isKnown = null,
        CancellationToken cancellationToken = default)
    {
        // One value gets one finding, from the first rule that matches it.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in SecretRules)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!rule.Hints.Any(hint => text.Contains(hint, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var line = 1;
            var counted = 0;
            var reported = 0;
            for (var match = rule.Pattern.Match(text); match.Success && reported < MaxMatchesPerRule; match = match.NextMatch())
            {
                cancellationToken.ThrowIfCancellationRequested();
                string value;
                if (rule.Id is PrivateKey or Certificate)
                {
                    // The first characters of two keys can be the same, so the whole block is the value.
                    var end = text.IndexOf("-----END", match.Index + match.Length, StringComparison.Ordinal);
                    value = text[match.Index..(end < 0 || end - match.Index > MaxPemBlockLength ? match.Index + match.Length : end)];
                }
                else
                {
                    value = match.Groups.Count > 1 ? match.Groups[1].Value : match.Value;
                    if (IsPlaceholder(value) || (rule.Id == SecretAssignment && IsOrdinaryValue(text, match.Index, value)))
                    {
                        continue;
                    }
                }

                if (!seen.Add(value))
                {
                    continue;
                }

                line += text.AsSpan(counted, match.Index - counted).Count('\n');
                counted = match.Index;
                var found = new CommitGuardMatch(rule.Id, value, line);
                if (isKnown?.Invoke(found) != true)
                {
                    reported++;
                    yield return found;
                }
            }
        }
    }

    /// <summary>At most the first 4 and the last 2 characters of a long value. A short value is hidden.</summary>
    public static string Mask(string value) =>
        value.Length >= 16 ? $"{value[..4]}••••{value[^2..]}" : "••••••";

    public static string Fingerprint(string ruleId, string path, string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{ruleId}\0{path}\0{value}")));

    private static bool IsPlaceholder(string value) =>
        value[0] is '$' or '<' or '{' or '%'
        || Placeholders.Any(part => value.Contains(part, StringComparison.OrdinalIgnoreCase));

    private static bool IsOrdinaryValue(string text, int matchStart, string value) =>
        !value.Any(char.IsAsciiLetter)
        || !value.Any(char.IsAsciiDigit)
        || WordPath.IsMatch(value)
        // "publicKeyToken" of a .NET assembly name is public.
        || text.AsSpan(0, matchStart).EndsWith("publicKey", StringComparison.OrdinalIgnoreCase);

    private static string FileName(string path) => path[(path.LastIndexOf('/') + 1)..];

    private sealed record Rule(string Id, string[] Hints, Regex Pattern);
}
