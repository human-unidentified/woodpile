using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class SidebarRowNameTests
{
    [Fact]
    public void ToString_ReturnsTheNameAScreenReaderMustSay()
    {
        Assert.Equal("feature", new SidebarFolderRow(SidebarFolderKey.Parse("heads/feature"), "feature", 0, true, false).ToString());
        Assert.Equal("feature/a", new BranchItem("feature/a", false, "a").ToString());
        Assert.Equal("origin/main", new SidebarRefItem("main", "abc", "origin/main").ToString());
    }
}
