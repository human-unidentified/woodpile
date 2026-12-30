using Woodpile.App.Views;

namespace Woodpile.Tests.App;

public sealed class RefNameFieldTests
{
    [Fact]
    public async Task BeforeFirstEdit_HasNoVisibleErrorAndCannotAccept()
    {
        var field = new RefNameField(["main"], text: "main");

        await field.ValidateInitialAsync();

        Assert.Equal("Branch \"main\" already exists.", field.Error);
        Assert.Null(field.VisibleError);
        Assert.True(field.IsExisting);
        Assert.False(field.IsValid);
        Assert.False(field.CanAccept);
        Assert.DoesNotContain("error", field.Classes);
    }

    [Fact]
    public void EmptyOrExistingName_ShowsErrorAndKeepsAcceptOff()
    {
        var field = new RefNameField(["main"]);

        field.Text = "  ";
        Assert.Equal("Enter a branch name.", field.VisibleError);
        Assert.False(field.CanAccept);

        field.Text = " main ";
        Assert.Equal("Branch \"main\" already exists.", field.VisibleError);
        Assert.True(field.IsExisting);
        Assert.False(field.CanAccept);

        field.Text = "topic";
        Assert.Null(field.Error);
        Assert.Null(field.VisibleError);
        Assert.False(field.IsExisting);
        Assert.True(field.CanAccept);
    }

    [Fact]
    public async Task TagMessages_UseTagWords()
    {
        var field = new RefNameField(
            ["v1"],
            validateName: (_, _) => Task.FromResult(false),
            emptyMessage: "Enter a tag name.",
            invalidMessage: "Tag name is not valid.",
            existingMessage: name => $"Tag \"{name}\" already exists.");

        field.Text = "v1";
        Assert.Equal("Tag \"v1\" already exists.", field.VisibleError);

        field.Text = "bad..name";
        await WaitUntilAsync(() => field.VisibleError == "Tag name is not valid.");
        Assert.False(field.CanAccept);

        field.Text = "";
        Assert.Equal("Enter a tag name.", field.VisibleError);
    }

    [Fact]
    public void ExistingName_IsAcceptedWhenTheRuleAllowsIt()
    {
        var transitions = new List<bool>();
        var field = new RefNameField(
            ["main"],
            validateName: (_, _) => throw new InvalidOperationException("Existing names are not checked in git."),
            allowExisting: true,
            acceptChanged: transitions.Add);

        field.Text = "main";

        Assert.Null(field.Error);
        Assert.Null(field.VisibleError);
        Assert.True(field.IsExisting);
        Assert.True(field.CanAccept);
        Assert.Equal([true], transitions);
    }

    [Fact]
    public async Task AsyncCheck_EnablesAfterTheResultAndKeepsTheButtonSteadyWhileChecking()
    {
        var gates = new Queue<TaskCompletionSource<bool>>();
        var transitions = new List<bool>();
        var field = new RefNameField(
            ["main"],
            validateName: (_, _) =>
            {
                var gate = new TaskCompletionSource<bool>();
                gates.Enqueue(gate);
                return gate.Task;
            },
            acceptChanged: transitions.Add);

        field.Text = "feature";
        Assert.False(field.CanAccept);
        Assert.False(field.IsValid);
        Assert.False(field.CanAccept);
        gates.Dequeue().SetResult(true);
        await WaitUntilAsync(() => field.CanAccept);
        Assert.Equal([true], transitions);

        field.Text = "other";
        Assert.False(field.CanAccept);
        Assert.True(field.IsValid);
        Assert.Equal([true], transitions);
        gates.Dequeue().SetResult(false);
        await WaitUntilAsync(() => !field.IsValid);
        Assert.Equal([true, false], transitions);
        Assert.Equal("Branch name is not valid.", field.VisibleError);
    }

    [Fact]
    public async Task StaleResult_IsIgnoredAndTheOldCheckIsCancelled()
    {
        var gates = new Queue<TaskCompletionSource<bool>>();
        var tokens = new List<CancellationToken>();
        var field = new RefNameField(
            validateName: (_, token) =>
            {
                var gate = new TaskCompletionSource<bool>();
                gates.Enqueue(gate);
                tokens.Add(token);
                return gate.Task;
            });

        RunContinuationsInline(() =>
        {
            field.Text = "one";
            field.Text = "two";
            Assert.True(tokens[0].IsCancellationRequested);
            Assert.False(tokens[1].IsCancellationRequested);

            gates.Dequeue().SetResult(true);
        });
        Assert.Null(field.Error);
        Assert.False(field.CanAccept);

        gates.Dequeue().SetResult(false);
        await WaitUntilAsync(() => field.VisibleError is not null);
        Assert.Equal("Branch name is not valid.", field.VisibleError);
    }

    [Fact]
    public async Task ValidatorException_ShowsTheInvalidMessage()
    {
        var field = new RefNameField(
            validateName: (_, _) => throw new InvalidOperationException("git failed"));

        field.Text = "feature";

        await WaitUntilAsync(() => field.VisibleError is not null);
        Assert.Equal("Branch name is not valid.", field.VisibleError);
        Assert.False(field.CanAccept);
    }

    [Fact]
    public void CancelPending_StopsTheCheck()
    {
        var gate = new TaskCompletionSource<bool>();
        CancellationToken? token = null;
        var field = new RefNameField(
            validateName: (_, given) =>
            {
                token = given;
                return gate.Task;
            });

        RunContinuationsInline(() =>
        {
            field.Text = "feature";
            field.CancelPending();
            gate.SetResult(true);
        });

        Assert.True(token!.Value.IsCancellationRequested);
        Assert.False(field.CanAccept);
    }

    [Fact]
    public async Task FirstEdit_DoesNotShowAHiddenInitialErrorWhileTheNewCheckRuns()
    {
        var gate = new TaskCompletionSource<bool>();
        var field = new RefNameField(
            ["main"],
            validateName: (_, _) => gate.Task,
            text: "main");
        await field.ValidateInitialAsync();
        Assert.NotNull(field.Error);
        Assert.Null(field.VisibleError);

        field.Text = "topic";

        Assert.Null(field.Error);
        Assert.Null(field.VisibleError);
        gate.SetResult(false);
        await WaitUntilAsync(() => field.VisibleError is not null);
        Assert.Equal("Branch name is not valid.", field.VisibleError);
    }

    // With no synchronization context, SetResult of a gate runs the rest of the check before it returns.
    private static void RunContinuationsInline(Action action)
    {
        var context = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            action();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var limit = DateTime.UtcNow.AddSeconds(2);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < limit, "The condition was not true in time.");
            await Task.Delay(5);
        }
    }
}
