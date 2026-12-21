namespace Woodpile.Platform.Logging;

public sealed class TabCommandLog : ICommandLog
{
    private readonly ICommandLog _inner;
    private readonly string _tab;

    public TabCommandLog(ICommandLog inner, string tab)
    {
        _inner = inner;
        _tab = tab;
    }

    public void Log(CommandLogEntry entry) => _inner.Log(entry with { Tab = _tab });
}
