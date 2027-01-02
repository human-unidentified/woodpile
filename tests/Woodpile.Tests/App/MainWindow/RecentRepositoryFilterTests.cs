using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class RecentRepositoryFilterTests
{
    private static readonly RecentRepositoryRow[] Rows =
    [
        new("/work/api", "Orders API", false),
        new("/work/web", "web", true),
        new("/home/отчёты", "Склад", false),
    ];

    [Fact]
    public void EmptyText_KeepsAllRowsInOrder()
    {
        Assert.Equal(Rows, RecentRepositoryFilter.Apply(Rows, null));
        Assert.Equal(Rows, RecentRepositoryFilter.Apply(Rows, "  "));
    }

    [Fact]
    public void EveryWord_MustMatchTheNameOrThePath()
    {
        Assert.Equal([Rows[0]], RecentRepositoryFilter.Apply(Rows, "orders work"));
        Assert.Equal([Rows[0], Rows[1]], RecentRepositoryFilter.Apply(Rows, "work"));
        Assert.Empty(RecentRepositoryFilter.Apply(Rows, "orders web"));
    }

    [Fact]
    public void Case_IsIgnored()
    {
        Assert.Equal([Rows[0]], RecentRepositoryFilter.Apply(Rows, "ORDERS api"));
        Assert.Equal([Rows[2]], RecentRepositoryFilter.Apply(Rows, "СКЛАД ОТЧЁТЫ"));
    }
}
