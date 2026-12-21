using System.Globalization;
using Woodpile.Core.Git;
using Woodpile.Core.Infra;

namespace Woodpile.App.ViewModels;

public sealed record CommandLogItem(
    DateTimeOffset Time,
    string Tab,
    string Command,
    string WorkingDirectory,
    TimeSpan Duration,
    int? ExitCode,
    string? Error)
{
    public bool IsError => ExitCode != 0;

    public string TimeText => Time.LocalDateTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    public string DurationText => $"{Duration.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture)} ms";

    public string ExitText => ExitCode?.ToString(CultureInfo.InvariantCulture) ?? "cancelled";

    public bool HasError => !string.IsNullOrWhiteSpace(Error);

    public string ErrorText => Error?.Trim() ?? string.Empty;

    public string CopyText => $"git {Command}";

    public string RowText => string.Join(
        '\t',
        TimeText,
        DurationText,
        ExitText,
        Tab,
        CopyText,
        WorkingDirectory,
        ErrorText.ReplaceLineEndings(" ").Replace('\t', ' '));

    public static CommandLogItem FromEntry(GitLogEntry entry)
    {
        var arguments = entry.Arguments.Select(QuoteArgument);
        var command = FileLog.MaskSecrets(string.Join(' ', arguments));
        return new CommandLogItem(
            DateTimeOffset.Now,
            entry.Tab ?? "git",
            command,
            entry.WorkingDirectory,
            entry.Duration,
            entry.ExitCode,
            entry.Error is null ? null : FileLog.MaskSecrets(entry.Error));
    }

    private static string QuoteArgument(string argument)
    {
        if (argument.Length == 0)
        {
            return "\"\"";
        }

        return argument.Any(char.IsWhiteSpace) || argument.Contains('"')
            ? "\"" + argument.Replace("\"", "\\\"", StringComparison.Ordinal) + "\""
            : argument;
    }
}
