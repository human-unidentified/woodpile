using System.Globalization;
using Woodpile.Platform.Logging;

namespace Woodpile.Git.Running;

public static class CommandLogText
{
    private static readonly string[] HiddenOptionPrefixes =
        [.. GitRunner.DefaultConfig.Select(setting => $"-c {setting} ")];

    public static string Join(IEnumerable<string> arguments) => string.Join(' ', arguments.Select(Quote));

    public static string CopyText(string command) => $"git {command}";

    public static string DisplayCommand(string command)
    {
        var stripped = true;
        while (stripped)
        {
            stripped = false;
            foreach (var option in HiddenOptionPrefixes)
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

    public static string ProgressCommandLine(IEnumerable<string> arguments) =>
        $"$ git {DisplayCommand(FileLog.MaskSecrets(Join(arguments)))}\n";

    public static string ProgressExitLine(int exitCode) =>
        $"Exit code {exitCode.ToString(CultureInfo.InvariantCulture)}\n";

    public static string ExitText(int? exitCode) => exitCode?.ToString(CultureInfo.InvariantCulture) ?? "cancelled";

    public static string ErrorText(string? error) => error?.Trim() ?? string.Empty;

    public static string RowText(
        string time,
        string duration,
        string exit,
        string tab,
        string copyText,
        string workingDirectory,
        string error) =>
        string.Join(
            '\t',
            time,
            duration,
            exit,
            tab,
            copyText,
            workingDirectory,
            error.ReplaceLineEndings(" ").Replace('\t', ' '));

    private static string Quote(string argument)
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
