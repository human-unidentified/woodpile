namespace Woodpile.Core.Git;

public sealed class TabGitLog : IGitLog
{
    private readonly IGitLog _inner;
    private readonly string _tab;

    public TabGitLog(IGitLog inner, string tab)
    {
        _inner = inner;
        _tab = tab;
    }

    public void Log(GitLogEntry entry) => _inner.Log(entry with { Tab = _tab });
}
