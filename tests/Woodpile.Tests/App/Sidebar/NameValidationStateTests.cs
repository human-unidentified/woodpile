using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class NameValidationStateTests
{
    [Fact]
    public void HeldKey_WithValidNames_NeverDisablesTheButton()
    {
        var transitions = new List<bool>();
        var state = new NameValidationState(transitions.Add);
        state.SetResult(true);

        for (var i = 0; i < 20; i++)
        {
            state.BeginCheck();
            Assert.False(state.CanAccept);
            state.SetResult(true);
        }

        Assert.Equal([true], transitions);
        Assert.True(state.CanAccept);
    }

    [Fact]
    public void HeldKey_WithInvalidNames_AppliesFalseOnceAndNeverEnables()
    {
        var transitions = new List<bool>();
        var state = new NameValidationState(transitions.Add);

        for (var i = 0; i < 20; i++)
        {
            state.BeginCheck();
            state.SetResult(false);
        }

        Assert.Equal([false], transitions);
    }

    [Fact]
    public void FirstResultFalse_IsApplied()
    {
        var transitions = new List<bool>();
        var state = new NameValidationState(transitions.Add);
        state.SetResult(false);

        Assert.Equal([false], transitions);
    }

    [Fact]
    public void FinalValueChange_RaisesOneTransition()
    {
        var transitions = new List<bool>();
        var state = new NameValidationState(transitions.Add);
        state.SetResult(true);
        state.BeginCheck();
        state.SetResult(false);

        Assert.Equal([true, false], transitions);
    }

    [Fact]
    public void CanAccept_IsFalseWhileACheckRuns()
    {
        var state = new NameValidationState(_ => { });
        state.SetResult(true);
        state.BeginCheck();

        Assert.False(state.CanAccept);
    }
}
