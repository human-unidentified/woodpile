using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Platform.Logging;

namespace Woodpile.App.ViewModels;

/// <summary>The history of one path and the diff of the selected commits.</summary>
public sealed partial class FileHistoryViewModel : ViewModelBase, IDisposable
{
    private readonly RepoSession? _session;
    private readonly IUiDispatcher _ui;
    private readonly SyntaxService? _syntax;
    private readonly FileLog? _fileLog;
    private readonly Func<bool> _isCovered;
    private bool _disposed;

    [ObservableProperty]
    private FileHistoryEntriesSource _entries = new();

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _header = "History";

    [ObservableProperty]
    private string _summary = string.Empty;

    [ObservableProperty]
    private string _diffHeader = "Select a commit";

    [ObservableProperty]
    private IReadOnlyList<DiffLine>? _diffLines;

    // Changes together with the lines of the diff.
    [ObservableProperty]
    private string? _diffHiddenNotice;

    [ObservableProperty]
    private IReadOnlyList<ImageComparison>? _diffImages;

    [ObservableProperty]
    private FileHistoryEntry? _selectedEntry;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BlameToolTip))]
    private bool _canBlame = true;

    /// <summary>The diff can still be the one of an older selection.</summary>
    public bool IsDiffOutdated { get; private set; }

    partial void OnIsOpenChanged(bool value) => OnPropertyChanged(nameof(CanSelectFirst));
}
