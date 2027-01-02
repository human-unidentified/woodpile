using System.Globalization;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;

namespace Woodpile.App.ViewModels;

public sealed record CommandLogItem(
    DateTimeOffset Time,
    string Tab,
    string Command,
    string WorkingDirectory,
    TimeSpan Duration,
    int? ExitCode,
    string? Error,
    bool IsNormalExit)
{
    public bool IsError => ExitCode != 0 && !IsNormalExit;

    public string TimeText => Time.LocalDateTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    public string DurationText => $"{Duration.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture)} ms";

    public string ExitText => CommandLogText.ExitText(ExitCode);

    public bool HasError => !string.IsNullOrWhiteSpace(Error);

    public string ErrorText => CommandLogText.ErrorText(Error);

    public string DisplayCommand => CommandLogText.DisplayCommand(Command);

    public string CopyText => CommandLogText.CopyText(Command);

    public string RowText => CommandLogText.RowText(
        TimeText, DurationText, ExitText, Tab, CopyText, WorkingDirectory, ErrorText);

    public static CommandLogItem FromEntry(CommandLogEntry entry) => new(
        DateTimeOffset.Now,
        entry.Tab ?? "git",
        FileLog.MaskSecrets(CommandLogText.Join(entry.Arguments)),
        entry.WorkingDirectory,
        entry.Duration,
        entry.ExitCode,
        entry.Error is null ? null : FileLog.MaskSecrets(entry.Error),
        entry.IsNormalExit);
}
