using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class SettingsSaveGateTests
{
    [Fact]
    public void Release_withSave_runsTheSaveOnce()
    {
        var gate = new SettingsSaveGate();
        var saves = 0;

        gate.Hold();
        Assert.True(gate.TrySkip());
        gate.Release(save: true, () => saves++);

        Assert.False(gate.IsHeld);
        Assert.Equal(1, saves);
    }

    [Fact]
    public void Release_withoutSave_doesNotSave_whenNothingWasSkipped()
    {
        var gate = new SettingsSaveGate();
        var saves = 0;

        gate.Hold();
        gate.Release(save: false, () => saves++);

        Assert.False(gate.IsHeld);
        Assert.Equal(0, saves);
    }

    [Fact]
    public void Release_withoutSave_savesASkippedSave()
    {
        var gate = new SettingsSaveGate();
        var saves = 0;

        gate.Hold();
        gate.TrySkip();
        gate.Release(save: false, () => saves++);

        Assert.Equal(1, saves);
    }

    [Fact]
    public void TrySkip_whenNotHeld_doesNotSkip()
    {
        Assert.False(new SettingsSaveGate().TrySkip());
    }
}
