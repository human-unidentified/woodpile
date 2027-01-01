using System.Diagnostics.CodeAnalysis;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.App.ViewModels.Flows;
using Woodpile.Git.Running;
using Woodpile.Platform.Shell;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
[SuppressMessage("Design", "CA1001", Justification = "xUnit calls IAsyncLifetime.DisposeAsync, which disposes the repository.")]
public sealed class CloseFlowGitTests : IAsyncLifetime
{
    private readonly TempRepo _repo = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-close-flow-").FullName;
    private readonly ImmediateDispatcher _ui = new();
    private readonly FakeDialogs _dialogs = new();
    private MainWindowViewModel _main = null!;
    private RepoTabViewModel _tab = null!;

    public async ValueTask InitializeAsync()
    {
        _repo.WriteFile("a.txt", "one\n");
        _repo.Commit("First");
        _main = new MainWindowViewModel(
            new SettingsStore(Path.Combine(_folder, "settings.json")), null, new PlatformShell(), _ui, _dialogs,
            Path.Combine(_folder, "cache"), _ => null);
        _tab = await TestTab.OpenAsync(_repo, _ui.Inner);
        _main.Tabs.Add(_tab);
        _main.ActiveTab = _tab;
        // Becoming the active tab turns the watcher on again; these tests drive refreshes themselves.
        _tab.SetRefreshMode(RefreshMode.Paused);
    }

    public ValueTask DisposeAsync()
    {
        _tab.Dispose();
        _repo.Dispose();
        TestDirectory.Delete(_folder);
        return ValueTask.CompletedTask;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TabConfirmation_ClosesOnlyWhenConfirmed(bool confirm)
    {
        _dialogs.Answer(new ConfirmOptionResult(confirm, false));
        await _main.Closing.TabAsync(_tab);

        var request = Assert.IsType<ConfirmOptionRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal("Close tab", request.Title);
        Assert.True(request.Dangerous);
        var option = Assert.IsType<ConfirmOption>(request.Option);
        Assert.Equal("Do not ask again", option.Label);
        Assert.Equal("Close without this question. You can turn it on again in Settings, General.", option.Tooltip);
        Assert.Null(option.OffWarning);
        Assert.False(option.IsChecked);
        Assert.Equal(!confirm, _main.Tabs.Contains(_tab));
        Assert.True(_main.ConfirmCloseTab);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WindowConfirmation_OnlyReturnsReadyWhenConfirmed(bool confirm)
    {
        _dialogs.Answer(new ConfirmOptionResult(confirm, false));
        var result = await _main.Closing.WindowAsync(emergency: false);

        var request = Assert.IsType<ConfirmOptionRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal("Close Woodpile", request.Title);
        Assert.True(request.Dangerous);
        var option = Assert.IsType<ConfirmOption>(request.Option);
        Assert.Equal("Do not ask again", option.Label);
        Assert.Equal("Close without this question. You can turn it on again in Settings, General.", option.Tooltip);
        Assert.Null(option.OffWarning);
        Assert.False(option.IsChecked);
        Assert.Equal(confirm ? CloseFlow.Result.Ready : CloseFlow.Result.Cancelled, result);
        Assert.Same(_tab, Assert.Single(_main.Tabs));
        Assert.True(_main.ConfirmClose);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BrowseConfirmation_UsesTheAnswer(bool confirm)
    {
        _dialogs.Answer(confirm);
        var result = await new CloseConfirmationFlow(_dialogs).BrowseAsync();

        Assert.Equal(confirm, result);
        var request = Assert.IsType<ConfirmRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal("Close Browse files", request.Title);
        Assert.True(request.Dangerous);
        Assert.Same(_tab, Assert.Single(_main.Tabs));
    }

    [Fact]
    public async Task EmergencyClose_WhenIdle_DoesNotAskAgain()
    {
        Assert.Equal(CloseFlow.Result.Ready, await _main.Closing.WindowAsync(emergency: true));
        Assert.Empty(_dialogs.Shown);
        Assert.Same(_tab, Assert.Single(_main.Tabs));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task WindowClose_WithRunningOperation_AsksOnlyTheOperationQuestion(bool emergency, bool confirm)
    {
        var gate = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = _main.Operations.RunAsync(_tab, ProgressTitle.Pull, (_, _) => gate.Task);
        _dialogs.Answer(confirm);
        try
        {
            var close = _main.Closing.WindowAsync(emergency);
            Assert.Equal(confirm, _tab.Progress.StopRequested);
            gate.TrySetResult(null);
            await run;
            Assert.Equal(confirm ? CloseFlow.Result.Ready : CloseFlow.Result.Cancelled, await close);
            var request = Assert.IsType<ConfirmRequest>(Assert.Single(_dialogs.Shown));
            Assert.Equal("Close Woodpile", request.Title);
            Assert.NotEqual("Close Woodpile and its open windows?", request.Question);
            Assert.True(request.Dangerous);
        }
        finally
        {
            gate.TrySetResult(null);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResetHardThatFailsDuringTheClose_ShowsItsError(bool wholeWindow)
    {
        var head = _repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var runner = new GitRunner(_repo.Runner.ExecutablePath);
        _main.Tabs.Remove(_tab);
        _tab.Dispose();
        _tab = await TestTab.OpenAsync(_repo, _ui.Inner, runner: runner);
        _main.Tabs.Add(_tab);
        _main.ActiveTab = _tab;
        _tab.SetRefreshMode(RefreshMode.Paused);
        _repo.WriteFile(".git/index.lock", string.Empty);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        runner.StartGate = gate.Task;
        // The reset is past the point where a stop can cancel it.
        var run = _main.Operations.RunAsync(
            _tab, ProgressTitle.For("Reset hard"), (_, _) => _tab.ResetHardAsync(head, [], CancellationToken.None));
        _dialogs.Answer(true);
        _dialogs.Answer(FakeDialogs.Close);

        var close = wholeWindow ? _main.Closing.WindowAsync(emergency: false) : _main.Closing.TabAsync(_tab);
        gate.SetResult();
        await run;
        await close;
        var error = Assert.Single(_dialogs.Shown.OfType<ShownError>());
        Assert.Equal("Reset hard failed", error.Title);
        Assert.Contains("index.lock", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TabClose_WithRunningOperation_AsksOnlyTheOperationQuestion(bool confirm)
    {
        var gate = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = _main.Operations.RunAsync(_tab, ProgressTitle.Pull, (_, _) => gate.Task);
        _dialogs.Answer(confirm);
        try
        {
            var close = _main.Closing.TabAsync(_tab);
            Assert.Equal(confirm, _tab.Progress.StopRequested);
            gate.TrySetResult(null);
            await run;
            await close;
            var request = Assert.IsType<ConfirmRequest>(Assert.Single(_dialogs.Shown));
            Assert.Equal("Close tab", request.Title);
            Assert.NotEqual("Close this repository tab?", request.Question);
            Assert.True(request.Dangerous);
            Assert.Equal(!confirm, _main.Tabs.Contains(_tab));
        }
        finally
        {
            gate.TrySetResult(null);
        }
    }

    [Fact]
    public async Task DuplicateWindowRequest_DoesNotAskTwice()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _dialogs.AnswerAsync(new ConfirmOptionResult(false, false), () => gate.Task);
        var first = _main.Closing.WindowAsync(emergency: false);
        Assert.Equal(CloseFlow.Result.Ignored, await _main.Closing.WindowAsync(emergency: false));
        gate.SetResult();
        Assert.Equal(CloseFlow.Result.Cancelled, await first);
        Assert.IsType<ConfirmOptionRequest>(Assert.Single(_dialogs.Shown));
    }

    [Fact]
    public async Task WindowClose_WithDoNotAskAgain_SavesTheChoice()
    {
        _dialogs.Answer(new ConfirmOptionResult(true, true));

        var result = await _main.Closing.WindowAsync(emergency: false);

        Assert.Equal(CloseFlow.Result.Ready, result);
        Assert.False(_main.ConfirmClose);
        Assert.True(_main.ConfirmCloseTab);
        var saved = new SettingsStore(Path.Combine(_folder, "settings.json")).Load();
        Assert.False(saved.General.ConfirmClose);
        Assert.True(saved.General.ConfirmCloseTab);
    }

    [Fact]
    public async Task WindowCancel_WithDoNotAskAgain_KeepsTheQuestion()
    {
        _dialogs.Answer(new ConfirmOptionResult(false, true));

        var result = await _main.Closing.WindowAsync(emergency: false);

        Assert.Equal(CloseFlow.Result.Cancelled, result);
        Assert.True(_main.ConfirmClose);
        Assert.True(_main.ConfirmCloseTab);
        var saved = new SettingsStore(Path.Combine(_folder, "settings.json")).Load();
        Assert.True(saved.General.ConfirmClose);
        Assert.True(saved.General.ConfirmCloseTab);
    }

    [Fact]
    public async Task WindowClose_WhenTheQuestionIsOff_DoesNotAsk()
    {
        _main.TurnOffCloseQuestion();
        Assert.False(_main.ConfirmClose);
        Assert.True(_main.ConfirmCloseTab);

        var result = await _main.Closing.WindowAsync(emergency: false);

        Assert.Equal(CloseFlow.Result.Ready, result);
        Assert.Empty(_dialogs.Shown);
        var saved = new SettingsStore(Path.Combine(_folder, "settings.json")).Load();
        Assert.False(saved.General.ConfirmClose);
        Assert.True(saved.General.ConfirmCloseTab);
    }

    [Fact]
    public async Task WindowClose_WhenTheQuestionIsOff_StillAsksAboutARunningOperation()
    {
        _main.TurnOffCloseQuestion();
        var gate = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = _main.Operations.RunAsync(_tab, ProgressTitle.Pull, (_, _) => gate.Task);
        _dialogs.Answer(true);
        try
        {
            var close = _main.Closing.WindowAsync(emergency: false);
            gate.TrySetResult(null);
            await run;
            Assert.Equal(CloseFlow.Result.Ready, await close);
            var request = Assert.IsType<ConfirmRequest>(Assert.Single(_dialogs.Shown));
            Assert.Equal("Close Woodpile", request.Title);
            Assert.NotEqual("Close Woodpile and its open windows?", request.Question);
            Assert.True(request.Dangerous);
            Assert.False(_main.ConfirmClose);
            Assert.True(_main.ConfirmCloseTab);
        }
        finally
        {
            gate.TrySetResult(null);
        }
    }

    [Fact]
    public async Task TabClose_WithDoNotAskAgain_SavesTheChoice()
    {
        _dialogs.Answer(new ConfirmOptionResult(true, true));

        await _main.Closing.TabAsync(_tab);

        Assert.DoesNotContain(_tab, _main.Tabs);
        Assert.False(_main.ConfirmCloseTab);
        Assert.True(_main.ConfirmClose);
        var saved = new SettingsStore(Path.Combine(_folder, "settings.json")).Load();
        Assert.False(saved.General.ConfirmCloseTab);
        Assert.True(saved.General.ConfirmClose);
    }

    [Fact]
    public async Task TabCancel_WithDoNotAskAgain_KeepsTheQuestion()
    {
        _dialogs.Answer(new ConfirmOptionResult(false, true));

        await _main.Closing.TabAsync(_tab);

        Assert.Contains(_tab, _main.Tabs);
        Assert.True(_main.ConfirmCloseTab);
        Assert.True(_main.ConfirmClose);
        var saved = new SettingsStore(Path.Combine(_folder, "settings.json")).Load();
        Assert.True(saved.General.ConfirmCloseTab);
        Assert.True(saved.General.ConfirmClose);
    }

    [Fact]
    public async Task TabClose_WhenTheQuestionIsOff_DoesNotAsk()
    {
        _main.TurnOffCloseTabQuestion();
        Assert.False(_main.ConfirmCloseTab);
        Assert.True(_main.ConfirmClose);

        await _main.Closing.TabAsync(_tab);

        Assert.DoesNotContain(_tab, _main.Tabs);
        Assert.Empty(_dialogs.Shown);
        var saved = new SettingsStore(Path.Combine(_folder, "settings.json")).Load();
        Assert.False(saved.General.ConfirmCloseTab);
        Assert.True(saved.General.ConfirmClose);
    }

    [Fact]
    public async Task TabClose_WhenTheQuestionIsOff_StillAsksAboutARunningOperation()
    {
        _main.TurnOffCloseTabQuestion();
        var gate = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = _main.Operations.RunAsync(_tab, ProgressTitle.Pull, (_, _) => gate.Task);
        _dialogs.Answer(true);
        try
        {
            var close = _main.Closing.TabAsync(_tab);
            gate.TrySetResult(null);
            await run;
            await close;
            var request = Assert.IsType<ConfirmRequest>(Assert.Single(_dialogs.Shown));
            Assert.Equal("Close tab", request.Title);
            Assert.NotEqual("Close this repository tab?", request.Question);
            Assert.True(request.Dangerous);
            Assert.DoesNotContain(_tab, _main.Tabs);
            Assert.False(_main.ConfirmCloseTab);
            Assert.True(_main.ConfirmClose);
        }
        finally
        {
            gate.TrySetResult(null);
        }
    }

    [Fact]
    public async Task WindowQuestionOff_StillAsksWhenClosingTab()
    {
        _main.TurnOffCloseQuestion();
        _dialogs.Answer(new ConfirmOptionResult(true, false));

        await _main.Closing.TabAsync(_tab);

        var request = Assert.IsType<ConfirmOptionRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal("Close tab", request.Title);
        Assert.DoesNotContain(_tab, _main.Tabs);
        Assert.False(_main.ConfirmClose);
        Assert.True(_main.ConfirmCloseTab);
    }

    [Fact]
    public async Task TabQuestionOff_StillAsksWhenClosingWindow()
    {
        _main.TurnOffCloseTabQuestion();
        _dialogs.Answer(new ConfirmOptionResult(true, false));

        var result = await _main.Closing.WindowAsync(emergency: false);

        var request = Assert.IsType<ConfirmOptionRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal("Close Woodpile", request.Title);
        Assert.Equal(CloseFlow.Result.Ready, result);
        Assert.True(_main.ConfirmClose);
        Assert.False(_main.ConfirmCloseTab);
    }

    private sealed class ImmediateDispatcher : IUiDispatcher
    {
        public InlineUiDispatcher Inner { get; } = new();
        public bool CheckAccess() => Inner.CheckAccess();
        public void Post(Action action) => Inner.Post(action);
        public void PostInBackground(Action action) => action();
        public Task InvokeAsync(Action action) => Inner.InvokeAsync(action);
        public Task InvokeAsync(Func<Task> action) => Inner.InvokeAsync(action);
        public Task<T> InvokeAsync<T>(Func<T> action) => Inner.InvokeAsync(action);
        public IUiTimer CreateTimer(TimeSpan interval, Action tick) => Inner.CreateTimer(interval, tick);
        public void Observe(Task task, string context) => Inner.Observe(task, context);
    }
}
