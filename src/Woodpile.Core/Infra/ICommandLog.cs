namespace Woodpile.Core.Infra;

public interface ICommandLog
{
    void Log(CommandLogEntry entry);
}
