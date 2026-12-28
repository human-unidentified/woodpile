namespace Woodpile.Git.Ops;

/// <summary>The wait before a watcher reports a burst: 300 ms after the last event, at most 2 s after the first one.</summary>
public sealed class EventPause
{
    public const int Milliseconds = 300;
    private const int MaxMilliseconds = 2000;

    private long? _firstEvent;

    public int Next(long now)
    {
        _firstEvent ??= now;
        return (int)Math.Clamp(_firstEvent.Value + MaxMilliseconds - now, 0, Milliseconds);
    }

    public int Next(TimeProvider time)
    {
        var timestamp = time.GetTimestamp();
        var frequency = time.TimestampFrequency;
        var now = timestamp / frequency * 1000 + timestamp % frequency * 1000 / frequency;
        return Next(now);
    }

    public void Reset() => _firstEvent = null;
}
