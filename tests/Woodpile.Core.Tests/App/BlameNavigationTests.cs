using Woodpile.App.ViewModels;

namespace Woodpile.Core.Tests.App;

public sealed class BlameNavigationTests
{
    private static readonly BlameTarget First = new("a.txt", "111");
    private static readonly BlameTarget Second = new("b.txt", "222");
    private static readonly BlameTarget Third = new("c.txt", "333");

    [Fact]
    public void Empty_HasNoCurrentAndCannotMove()
    {
        var navigation = new BlameNavigation();

        Assert.Null(navigation.Current);
        Assert.False(navigation.CanGoBack);
        Assert.False(navigation.CanGoForward);
        Assert.Null(navigation.Back(0));
    }

    [Fact]
    public void Push_ThenBack_ReturnsPreviousWithRememberedLine()
    {
        var navigation = new BlameNavigation();
        navigation.Push(First, 0);
        navigation.Push(Second, 42);

        var back = navigation.Back(7);

        Assert.Equal(First with { Line = 42 }, back);
        Assert.True(navigation.CanGoForward);
        Assert.False(navigation.CanGoBack);
        Assert.Equal(Second with { Line = 7 }, navigation.Forward(42));
    }

    [Fact]
    public void Push_AfterBack_DropsForwardSteps()
    {
        var navigation = new BlameNavigation();
        navigation.Push(First, 0);
        navigation.Push(Second, 1);
        navigation.Back(1);

        navigation.Push(Third, 1);

        Assert.False(navigation.CanGoForward);
        Assert.Equal(Third, navigation.Current);
        Assert.Equal(First with { Line = 1 }, navigation.Back(0));
    }

    [Fact]
    public void Clear_RemovesAllSteps()
    {
        var navigation = new BlameNavigation();
        navigation.Push(First, 0);

        navigation.Clear();

        Assert.Null(navigation.Current);
        Assert.False(navigation.CanGoBack);
    }
}
