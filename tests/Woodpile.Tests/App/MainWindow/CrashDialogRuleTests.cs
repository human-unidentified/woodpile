using Woodpile.App;
using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class CrashDialogRuleTests
{
    private static readonly TimeSpan AtStart = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan Later = TimeSpan.FromMinutes(10);

    [Fact]
    public void KindOf_SecondError_HasNoContinue()
    {
        var rule = new CrashDialogRule(StartMode.Normal);

        rule.AddError();
        Assert.Equal(CrashDialogKind.RestartOrContinue, rule.KindOf(AtStart));
        rule.AddError();
        Assert.Equal(CrashDialogKind.RestartOrClose, rule.KindOf(AtStart));
        Assert.Equal(CrashDialogKind.RestartOrClose, rule.KindOf(Later));
    }

    [Fact]
    public void KindOf_ManyErrorsBeforeTheFirstDialog_HasNoContinue()
    {
        var rule = new CrashDialogRule(StartMode.Normal);

        rule.AddError();
        rule.AddError();

        Assert.Equal(CrashDialogKind.RestartOrClose, rule.KindOf(AtStart));
    }

    [Fact]
    public void KindOf_ErrorAtTheStartAfterARestart_OffersNoSecondRestartWithTheTabs()
    {
        var rule = new CrashDialogRule(StartMode.Restarted);
        rule.AddError();

        Assert.Equal(CrashDialogKind.OpenWithoutTabsOrClose, rule.KindOf(AtStart));
        rule.AddError();
        Assert.Equal(CrashDialogKind.OpenWithoutTabsOrClose, rule.KindOf(AtStart));
    }

    [Fact]
    public void KindOf_ErrorLongAfterARestart_IsAFirstError()
    {
        var rule = new CrashDialogRule(StartMode.Restarted);
        rule.AddError();

        Assert.Equal(CrashDialogKind.RestartOrContinue, rule.KindOf(Later));
    }

    [Fact]
    public void KindOf_StartWithoutTabs_IsAFirstError()
    {
        var rule = new CrashDialogRule(StartMode.WithoutTabs);
        rule.AddError();

        Assert.Equal(CrashDialogKind.RestartOrContinue, rule.KindOf(AtStart));
    }
}
