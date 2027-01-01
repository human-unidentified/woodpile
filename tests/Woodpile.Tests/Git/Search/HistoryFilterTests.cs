using System.Globalization;
using Woodpile.Git.Model;
using Woodpile.Git.Search;

namespace Woodpile.Tests.Git.Search;

public sealed class HistoryFilterTests
{
    [Fact]
    public void EmptyFilter_ReturnsEveryLoadedCommit()
    {
        var index = CreateIndex(
            ("Alice", Local(2025, 3, 10, 12)),
            ("Bob", Local(2025, 3, 11, 12)));

        Assert.Equal([0, 1], index.Filter(HistoryFilter.Empty, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Authors_MatchExactNamesCaseInsensitively_AndCombineWithOr()
    {
        var index = CreateIndex(
            ("Alice", Local(2025, 3, 10, 12)),
            ("Bob", Local(2025, 3, 11, 12)),
            ("Alicia", Local(2025, 3, 12, 12)),
            ("Carol", Local(2025, 3, 13, 12)));

        Assert.Equal([0], index.Filter(new HistoryFilter(["alice"], null, null), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal([0, 2], index.Filter(new HistoryFilter(["ALICE", "Alicia"], null, null), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal([0, 1], index.Filter(new HistoryFilter(["Alice", "Bob"], null, null), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Empty(index.Filter(new HistoryFilter(["Unknown"], null, null), cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public void DateRange_IncludesWholeLocalFromAndToDays()
    {
        var index = CreateIndex(
            ("Alice", Local(2025, 3, 9, 23, 59, 59)),
            ("Alice", Local(2025, 3, 10, 0, 0, 0)),
            ("Alice", Local(2025, 3, 11, 12, 0, 0)),
            ("Alice", Local(2025, 3, 12, 23, 59, 59)),
            ("Alice", Local(2025, 3, 13, 0, 0, 0)));

        var from = new DateOnly(2025, 3, 10);
        var to = new DateOnly(2025, 3, 12);
        Assert.Equal([1, 2, 3], index.Filter(new HistoryFilter([], from, to), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal([1, 2, 3, 4], index.Filter(new HistoryFilter([], from, null), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal([0, 1, 2, 3], index.Filter(new HistoryFilter([], null, to), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal([1, 2, 3], index.Filter(new HistoryFilter([], from, from.AddDays(2)), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Empty(index.Filter(new HistoryFilter([], to, from), cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public void DateRange_UsesLocalCalendarDayOfTimestamp()
    {
        var instant = new DateTimeOffset(2025, 3, 10, 23, 30, 0, TimeSpan.Zero);
        var localDate = DateOnly.FromDateTime(instant.ToLocalTime().DateTime);
        var index = CreateIndex(("Alice", instant));

        Assert.Equal([0], index.Filter(new HistoryFilter([], localDate, localDate), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Empty(index.Filter(new HistoryFilter([], localDate.AddDays(1), localDate.AddDays(1)), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Empty(index.Filter(new HistoryFilter([], localDate.AddDays(-1), localDate.AddDays(-1)), cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public void DateRange_IncludesPost2038CommitOnItsActualDay()
    {
        var date = new DateOnly(2100, 1, 1);
        var instant = new DateTimeOffset(2100, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var index = CreateIndex(("Alice", instant));

        Assert.Equal(instant, index.GetDate(0));
        Assert.Equal([0], index.Filter(new HistoryFilter([], date, date), TimeZoneInfo.Utc, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Empty(index.Filter(new HistoryFilter([], date.AddDays(1), date.AddDays(1)), TimeZoneInfo.Utc, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public void DateRange_UsesLocalDateAcrossSkippedMidnight()
    {
        var zone = MidnightTransitionZone();
        var beforeSkip = new DateTimeOffset(2026, 3, 8, 4, 59, 59, TimeSpan.Zero);
        var firstAfterSkip = new DateTimeOffset(2026, 3, 8, 5, 0, 0, TimeSpan.Zero);
        Assert.Equal(new TimeSpan(-5, 0, 0), TimeZoneInfo.ConvertTime(beforeSkip, zone).Offset);
        Assert.Equal(new TimeSpan(-4, 0, 0), TimeZoneInfo.ConvertTime(firstAfterSkip, zone).Offset);
        var index = CreateIndex(("Alice", beforeSkip), ("Alice", firstAfterSkip));
        var march7 = new DateOnly(2026, 3, 7);
        var march8 = new DateOnly(2026, 3, 8);

        Assert.Equal([1], index.Filter(new HistoryFilter([], march8, null), zone, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal([0], index.Filter(new HistoryFilter([], null, march7), zone, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal([0], index.Filter(new HistoryFilter([], march7, march7), zone, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Empty(index.Filter(new HistoryFilter([], null, march7.AddDays(-1)), zone, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public void DateRange_UsesLocalDateAcrossRepeatedMidnight()
    {
        var zone = MidnightTransitionZone();
        var beforeDay = new DateTimeOffset(2026, 11, 1, 3, 59, 59, TimeSpan.Zero);
        var firstMidnight = new DateTimeOffset(2026, 11, 1, 4, 0, 0, TimeSpan.Zero);
        var secondMidnight = new DateTimeOffset(2026, 11, 1, 5, 0, 0, TimeSpan.Zero);
        var afterMidnight = new DateTimeOffset(2026, 11, 1, 6, 0, 0, TimeSpan.Zero);
        Assert.Equal(new TimeSpan(-4, 0, 0), TimeZoneInfo.ConvertTime(firstMidnight, zone).Offset);
        Assert.Equal(new TimeSpan(-5, 0, 0), TimeZoneInfo.ConvertTime(secondMidnight, zone).Offset);
        var index = CreateIndex(
            ("Alice", beforeDay),
            ("Alice", firstMidnight),
            ("Alice", secondMidnight),
            ("Alice", afterMidnight));
        var october31 = new DateOnly(2026, 10, 31);
        var november1 = new DateOnly(2026, 11, 1);

        Assert.Equal([1, 2, 3], index.Filter(new HistoryFilter([], november1, november1), zone, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal([1, 2, 3], index.Filter(new HistoryFilter([], november1, null), zone, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal([0], index.Filter(new HistoryFilter([], null, october31), zone, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal([0, 1, 2, 3], index.Filter(new HistoryFilter([], october31, november1), zone, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Filter_CombinesAuthorsAndDatesWithAnd()
    {
        var index = CreateIndex(
            ("Alice", Local(2025, 3, 10, 9)),
            ("Alice", Local(2025, 3, 20, 9)),
            ("Bob", Local(2025, 3, 12, 9)));

        var filter = new HistoryFilter(["Alice"], new DateOnly(2025, 3, 1), new DateOnly(2025, 3, 15));
        Assert.Equal([0], index.Filter(filter, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Filter_CanBeCancelled()
    {
        var commits = new List<Commit>();
        for (var i = 0; i < 2048; i++)
        {
            commits.Add(CommitAt(i, "Alice", Local(2025, 3, 10, 12)));
        }

        var index = new HistoryIndex();
        index.AddBatch(commits);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            index.Filter(new HistoryFilter(["Alice"], null, null), cancellation.Token));
        Assert.Throws<OperationCanceledException>(() =>
            index.FilterRange(new HistoryFilter(["Alice"], null, null), 1, 10, cancellation.Token));
    }

    [Fact]
    public void FilterRange_OnlyReadsTheRequestedBatch()
    {
        var index = CreateIndex(
            ("Alice", Local(2025, 3, 10, 12)),
            ("Bob", Local(2025, 3, 10, 12)),
            ("Alice", Local(2025, 3, 10, 12)),
            ("Alice", Local(2025, 3, 10, 12)));

        Assert.Equal([2, 3], index.FilterRange(new HistoryFilter(["Alice"], null, null), 2, 4, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(["Alice", "Bob"], index.GetAuthors());
    }

    private static HistoryIndex CreateIndex(params (string Author, DateTimeOffset Date)[] commits)
    {
        var index = new HistoryIndex();
        var models = new List<Commit>(commits.Length);
        for (var i = 0; i < commits.Length; i++)
        {
            models.Add(CommitAt(i, commits[i].Author, commits[i].Date));
        }

        index.AddBatch(models);
        return index;
    }

    private static Commit CommitAt(int index, string author, DateTimeOffset date) =>
        new(index.ToString("x40", CultureInfo.InvariantCulture), [], author, $"{author}@example.invalid", date, $"Commit {index}");

    private static DateTimeOffset Local(int year, int month, int day, int hour = 0, int minute = 0, int second = 0) =>
        new(new DateTime(year, month, day, hour, minute, second, DateTimeKind.Local));

    private static TimeZoneInfo MidnightTransitionZone()
    {
        var start = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 0, 0, 0), 3, 8);
        var end = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 1, 0, 0), 11, 1);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2030, 12, 31, 0, 0, 0, DateTimeKind.Utc),
            TimeSpan.FromHours(1),
            start,
            end);
        return TimeZoneInfo.CreateCustomTimeZone(
            "Test/MidnightTransitions",
            TimeSpan.FromHours(-5),
            "Test",
            "Standard",
            "Daylight",
            [rule]);
    }
}
