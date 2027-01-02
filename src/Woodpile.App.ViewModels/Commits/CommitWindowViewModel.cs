using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Platform.Logging;

namespace Woodpile.App.ViewModels;

/// <summary>One commit in its own window. It reads the repository of a tab and never changes it.</summary>
public sealed partial class CommitWindowViewModel : ViewModelBase, IDisposable
{
    private readonly RepoTabViewModel _tab;
    private bool _disposed;

    [ObservableProperty]
    private IReadOnlyList<RefBadge> _labels;

    internal CommitWindowViewModel(
        RepoTabViewModel tab,
        HistoryRow commit,
        DiffDisplayViewModel diff,
        SyntaxService syntax,
        IUiDispatcher ui,
        FileLog? fileLog)
    {
        _tab = tab;
        Commit = commit;
        Diff = diff;
        Title = $"{commit.ShortSha} {commit.Subject} ({tab.Title})";
        _labels = commit.Labels;
        Details = new CommitDetailsViewModel(
            tab.Session, ui, syntax, fileLog,
            updateSelectedCommitMarks: _ => { },
            cancelEligibility: () => { },
            resetEligibility: () => { },
            startEligibilityCheck: _ => { },
            isOnScreen: () => true,
            filesAsTree: () => tab.FilesAsTree,
            whitespace: () => diff.Whitespace);

        tab.RefLabelsChanged += OnRefLabelsChanged;
        tab.PropertyChanged += OnTabPropertyChanged;
        tab.Closed += OnTabClosed;
        diff.PropertyChanged += OnDiffPropertyChanged;
    }

    public event Action? CloseRequested;

    public CommitDetailsViewModel Details { get; }

    internal RepoTabViewModel Tab => _tab;

    public DiffDisplayViewModel Diff { get; }

    public HistoryRow Commit { get; }

    public string Title { get; }

    /// <summary>Reads the commit. A second call reads it again.</summary>
    public Task LoadAsync() => Details.ShowSingleCommitAsync(Commit);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _tab.RefLabelsChanged -= OnRefLabelsChanged;
        _tab.PropertyChanged -= OnTabPropertyChanged;
        _tab.Closed -= OnTabClosed;
        Diff.PropertyChanged -= OnDiffPropertyChanged;
        Details.Dispose();
    }

    private void OnRefLabelsChanged() => Labels = _tab.LabelsOf(Commit.Sha) ?? Labels;

    private void OnTabClosed() => CloseRequested?.Invoke();

    private void OnTabPropertyChanged(object? _, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RepoTabViewModel.FilesAsTree))
        {
            Details.RefreshCommitTreeOnFilesAsTreeChanged();
        }
    }

    private void OnDiffPropertyChanged(object? _, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DiffDisplayViewModel.IgnoreLineEndingChanges)
            or nameof(DiffDisplayViewModel.IgnoreWhitespaceChanges))
        {
            Details.ReloadDiff();
        }
    }
}
