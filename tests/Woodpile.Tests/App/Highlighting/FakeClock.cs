namespace Woodpile.Tests.App.Highlighting;

/// <summary>Time moves only when a test says so. The highlighter reads it twice for each try of a line.</summary>
internal sealed class FakeClock(Func<int, TimeSpan> step) : TimeProvider
{
    private long _now;

    public int Calls { get; private set; }

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => _now += step(++Calls).Ticks;
}
