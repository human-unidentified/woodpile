using System.Text;

namespace Woodpile.Core.Infra;

public sealed class AppLog
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private readonly string _logPath;
    private readonly object _gate = new();

    public AppLog(string logsDirectory)
    {
        _logPath = Path.Combine(logsDirectory, "critical.log");
    }

    public string LogPath => _logPath;

    public void WriteCritical(string context, Exception exception) =>
        WriteCritical(context, exception.ToString());

    public void WriteCritical(string context, string details)
    {
        try
        {
            var directory = Path.GetDirectoryName(_logPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var line = $"[{DateTimeOffset.Now:O}] {context}{Environment.NewLine}{details}{Environment.NewLine}{Environment.NewLine}";
            lock (_gate)
            {
                File.AppendAllText(_logPath, line, Utf8NoBom);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
