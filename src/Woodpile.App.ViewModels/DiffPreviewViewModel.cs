using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

/// <summary>A diff of several files in its own window. It follows the diff options of the main window.</summary>
public sealed partial class DiffPreviewViewModel : ViewModelBase, IDisposable
{
    private readonly RepoTabViewModel _tab;
    private readonly Func<DiffWhitespace, int?, CancellationToken, Task<IReadOnlyList<DiffFile>>> _read;
    private readonly string _emptyText;
    private CancellationTokenSource? _load;

    [ObservableProperty]
    private IReadOnlyList<DiffLine>? _lines;

    [ObservableProperty]
    private string? _hiddenNotice;

    public DiffPreviewViewModel(
        DiffDisplayViewModel display,
        RepoTabViewModel tab,
        Func<DiffWhitespace, int?, CancellationToken, Task<IReadOnlyList<DiffFile>>> read,
        string emptyText)
    {
        Display = display;
        _tab = tab;
        _read = read;
        _emptyText = emptyText;
        display.PropertyChanged += OnDisplayPropertyChanged;
    }

    /// <summary>The window answers with <see cref="LoadAsync"/>, so that it can show the errors.</summary>
    public event Action? ReloadRequested;

    public DiffDisplayViewModel Display { get; }

    public LargeDiffState LargeDiff { get; } = new();

    public async Task LoadAsync()
    {
        _load?.Cancel();
        using var load = new CancellationTokenSource();
        _load = load;
        var token = load.Token;
        LargeDiff.Begin(nameof(DiffPreviewViewModel), () => ReloadRequested?.Invoke());
        try
        {
            DiffWhitespace whitespace;
            IReadOnlyList<DiffFile> files;
            IReadOnlyList<DiffFile>? exact;
            do
            {
                whitespace = Display.Whitespace;
                files = await _read(whitespace, LargeDiff.Limit, token);
                // git leaves out a file with only ignored changes, so the exact diff names all files.
                exact = whitespace == DiffWhitespace.Exact ? null : await _read(DiffWhitespace.Exact, LargeDiff.Limit, token);
                token.ThrowIfCancellationRequested();
            }
            while (whitespace != Display.Whitespace);

            (var lines, HiddenNotice) = _tab.PreviewDiff(files, _emptyText, exact);
            Lines = lines;
            LargeDiff.Notice = lines.Any(LargeDiffState.IsLargeLine) ? LargeDiffState.SomeMessage : null;
        }
        catch (OperationCanceledException) when (load.IsCancellationRequested)
        {
        }
        finally
        {
            if (_load == load)
            {
                _load = null;
            }
        }
    }

    public void Dispose()
    {
        Display.PropertyChanged -= OnDisplayPropertyChanged;
        _load?.Cancel();
        _load?.Dispose();
    }

    private void OnDisplayPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DiffDisplayViewModel.IgnoreLineEndingChanges)
            or nameof(DiffDisplayViewModel.IgnoreWhitespaceChanges))
        {
            ReloadRequested?.Invoke();
        }
    }
}
