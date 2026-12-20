using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Woodpile.Core.Git;

namespace Woodpile.Core.Infra;

public sealed class FileLog : IGitLog
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly Regex CredentialPattern = new(
        @"(?<scheme>https?://|ssh://)[^/@\s]+@",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private readonly string _logsDirectory;
    private readonly string _defaultTab;
    private readonly Func<DateTimeOffset> _clock;
    private readonly int _retentionDays;
    private readonly object _gate = new();
    private DateTime? _lastPruneDate;

    public FileLog(
        string logsDirectory,
        string defaultTab = "app",
        Func<DateTimeOffset>? clock = null,
        int retentionDays = 14)
    {
        _logsDirectory = logsDirectory;
        _defaultTab = defaultTab;
        _clock = clock ?? (() => DateTimeOffset.Now);
        _retentionDays = Math.Max(1, retentionDays);

        try
        {
            lock (_gate)
            {
                TryPruneOldFiles(_clock());
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    public event Action<GitLogEntry>? CommandLogged;

    public string LogsDirectory => _logsDirectory;

    public string CurrentLogPath => Path.Combine(
        _logsDirectory,
        $"woodpile-{_clock().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.log");

    public void Log(GitLogEntry entry)
    {
        var level = entry.ExitCode == 0 ? "INFO" : "ERROR";
        var arguments = string.Join(' ', entry.Arguments);
        var exit = entry.ExitCode?.ToString(CultureInfo.InvariantCulture) ?? "cancelled";
        var message = $"git {arguments} | cwd={entry.WorkingDirectory} | duration={entry.Duration.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture)}ms | exit={exit}";
        if (!string.IsNullOrWhiteSpace(entry.Error))
        {
            message += $" | stderr={entry.Error.Trim()}";
        }

        WriteLine(level, entry.Tab ?? _defaultTab, message);
        CommandLogged?.Invoke(entry);
    }

    public void Info(string tab, string message) => WriteLine("INFO", tab, message);

    public void Warn(string tab, string message) => WriteLine("WARN", tab, message);

    public void Error(string tab, string message) => WriteLine("ERROR", tab, message);

    public void Error(string tab, Exception exception) => WriteLine("ERROR", tab, exception.ToString());

    public static string MaskSecrets(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        try
        {
            return CredentialPattern.Replace(text, "${scheme}***@");
        }
        catch (RegexMatchTimeoutException)
        {
            return text;
        }
    }

    private void WriteLine(string level, string tab, string message)
    {
        try
        {
            var now = _clock();
            Directory.CreateDirectory(_logsDirectory);
            var line = $"{now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)} | {level} | {tab} | {MaskSecrets(message)}{Environment.NewLine}";
            lock (_gate)
            {
                File.AppendAllText(CurrentLogPath, line, Utf8NoBom);
                TryPruneOldFiles(now);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void TryPruneOldFiles(DateTimeOffset now)
    {
        var date = now.Date;
        if (_lastPruneDate == date)
        {
            return;
        }

        _lastPruneDate = date;
        PruneOldFiles(now);
    }

    private void PruneOldFiles(DateTimeOffset now)
    {
        if (!Directory.Exists(_logsDirectory))
        {
            return;
        }

        var cutoff = now.Date.AddDays(-(_retentionDays - 1));
        foreach (var file in Directory.EnumerateFiles(_logsDirectory, "woodpile-*.log"))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            if (!name.StartsWith("woodpile-", StringComparison.Ordinal))
            {
                continue;
            }

            var dateText = name["woodpile-".Length..];
            if (!DateTime.TryParseExact(dateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                continue;
            }

            if (date < cutoff)
            {
                try
                {
                    File.Delete(file);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
    }
}
