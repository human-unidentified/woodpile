using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Model;

namespace Woodpile.Tests.App.Fakes;

/// <summary>Answers the dialogs from a queue. A dialog with no matching answer fails the test.</summary>
internal sealed class FakeDialogs : IDialogs
{
    /// <summary>The answer for an error dialog: the user closes it.</summary>
    public static readonly object Close = new();

    private readonly Queue<(object? Answer, Action? WhileOpen)> _answers = new();

    /// <summary>The request of each dialog, in the order of the calls.</summary>
    public List<object> Shown { get; } = [];

    public int UnusedAnswers => _answers.Count;

    /// <param name="whileOpen">What happens in the app before the user answers.</param>
    public void Answer(object? answer, Action? whileOpen = null) => _answers.Enqueue((answer, whileOpen));

    public Task<FetchDialogResult?> ShowFetchAsync(FetchDialogRequest request) =>
        Task.FromResult((FetchDialogResult?)Show(request, answer => answer is null or FetchDialogResult));

    public Task<PushDialogResult?> ShowPushAsync(PushDialogRequest request) =>
        Task.FromResult((PushDialogResult?)Show(request, answer => answer is null or PushDialogResult));

    public Task<PullDialogResult?> ShowPullAsync(PullDialogRequest request) =>
        Task.FromResult((PullDialogResult?)Show(request, answer => answer is null or PullDialogResult));

    public Task<MergeDialogResult?> ShowMergeAsync(MergeDialogRequest request) =>
        Task.FromResult((MergeDialogResult?)Show(request, answer => answer is null or MergeDialogResult));

    public Task<WorktreeCreateDialogResult?> ShowWorktreeCreateAsync(WorktreeCreateDialogRequest request) =>
        Task.FromResult((WorktreeCreateDialogResult?)Show(request, answer => answer is null or WorktreeCreateDialogResult));

    public Task<DeleteWorktreeDialogResult?> ShowDeleteWorktreeAsync(DeleteWorktreeDialogRequest request) =>
        Task.FromResult((DeleteWorktreeDialogResult?)Show(request, answer => answer is null or DeleteWorktreeDialogResult));

    public Task<WorktreeMetadata?> ShowWorktreeLabelsAsync(WorktreeLabelsDialogRequest request) =>
        Task.FromResult((WorktreeMetadata?)Show(request, answer => answer is null or WorktreeMetadata));

    public Task ShowDiffPreviewAsync(DiffPreviewDialogRequest request)
    {
        Show(request, answer => answer == Close);
        return Task.CompletedTask;
    }

    public Task<bool> ConfirmAsync(ConfirmRequest request) =>
        Task.FromResult((bool)Show(request, answer => answer is bool)!);

    public Task<string?> PickSaveFileAsync(SaveFileDialogRequest request) =>
        Task.FromResult((string?)Show(request, answer => answer is null or string));

    public Task ShowErrorAsync(string title, string message)
    {
        Show(new ShownError(title, message), answer => answer == Close);
        return Task.CompletedTask;
    }

    private object? Show(object request, Func<object?, bool> fits)
    {
        Shown.Add(request);
        if (!_answers.TryDequeue(out var next) || !fits(next.Answer))
        {
            Assert.Fail($"Unexpected dialog: {request}");
        }

        next.WhileOpen?.Invoke();
        return next.Answer;
    }
}
