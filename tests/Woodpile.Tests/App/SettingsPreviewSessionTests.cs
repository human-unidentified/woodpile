using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class SettingsPreviewSessionTests
{
    private readonly SettingsSaveGate _gate = new();
    private readonly List<string> _applied = [];
    private int _saves;

    [Fact]
    public void Change_appliesTheResult_andDoesNotSave()
    {
        var session = Start("original");

        session.Change("edited");

        Assert.Equal(["edited"], _applied);
        Assert.True(_gate.IsHeld);
        Assert.Equal(0, _saves);
    }

    [Fact]
    public void Cancel_appliesTheSnapshot_andDoesNotSave()
    {
        var session = Start("original");
        session.Change("edit 1");
        session.Change("edit 2");

        session.Cancel();

        Assert.Equal("original", _applied[^1]);
        Assert.False(_gate.IsHeld);
        Assert.Equal(0, _saves);
    }

    [Fact]
    public void Accept_appliesTheResult_andSavesOnce()
    {
        var session = Start("original");
        session.Change("edit 1");

        session.Accept("final");

        Assert.Equal("final", _applied[^1]);
        Assert.False(_gate.IsHeld);
        Assert.Equal(1, _saves);
    }

    [Fact]
    public void Cancel_savesAnOutsideSaveThatWasSkipped()
    {
        var session = Start("original");
        Assert.True(_gate.TrySkip());

        session.Cancel();

        Assert.Equal(1, _saves);
    }

    [Fact]
    public void AfterTheSessionEnds_furtherCallsDoNothing()
    {
        var session = Start("original");
        session.Accept("final");
        var applied = _applied.Count;

        session.Cancel();
        session.Change("late");
        session.Accept("late");

        Assert.Equal(applied, _applied.Count);
        Assert.Equal(1, _saves);
        Assert.True(session.IsFinished);
    }

    [Fact]
    public void Cancel_releasesTheGate_evenWhenApplyThrows()
    {
        var session = new SettingsPreviewSession<string>(
            "original",
            _ => throw new InvalidOperationException(),
            _gate,
            () => _saves++);

        Assert.Throws<InvalidOperationException>(session.Cancel);

        Assert.False(_gate.IsHeld);
    }

    private SettingsPreviewSession<string> Start(string snapshot) =>
        new(snapshot, _applied.Add, _gate, () => _saves++);
}
