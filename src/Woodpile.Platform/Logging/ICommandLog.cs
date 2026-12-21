namespace Woodpile.Platform.Logging;

public interface ICommandLog
{
    void Log(CommandLogEntry entry);
}
