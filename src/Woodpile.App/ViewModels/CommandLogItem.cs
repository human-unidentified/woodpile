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
    // The options that GitRunner.BuildArguments adds to every call.
    private static readonly string[] DefaultOptions = ["-c core.quotepath=false ", "-c color.ui=false "];

    public bool IsError => ExitCode != 0;

    public string TimeText => Time.LocalDateTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    public string DurationText => $"{Duration.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture)} ms";

    public string ExitText => ExitCode?.ToString(CultureInfo.InvariantCulture) ?? "cancelled";

    public bool HasError => !string.IsNullOrWhiteSpace(Error);

    public string ErrorText => Error?.Trim() ?? string.Empty;

    public string DisplayCommand => StripDefaultOptions(Command);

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

    public static CommandLogItem FromEntry(CommandLogEntry entry)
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

    private static string StripDefaultOptions(string command)
    {
        var stripped = true;
        while (stripped)
        {
            stripped = false;
            foreach (var option in DefaultOptions)
            {
                if (command.StartsWith(option, StringComparison.Ordinal))
                {
                    command = command[option.Length..];
                    stripped = true;
                }
            }
        }

        return command;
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
