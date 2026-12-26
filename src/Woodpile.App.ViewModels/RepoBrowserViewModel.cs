using System.ComponentModel;
using System.Runtime.CompilerServices;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels;

/// <summary>
/// The model of one Browse files window. It listens to its tab until <see cref="Dispose"/>:
/// Dispose cancels the git calls, unsubscribes from the tab and drops the data.
/// </summary>
public sealed partial class RepoBrowserViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly RepoSession _session;
    private readonly RepoTreeOps _ops;
    private readonly RepoTreeCache _cache;
    private readonly IRepoBrowserHost _host;
    private readonly Func<string, Exception, string> _describeError;
    private readonly Action<Task> _observeBackground;
    private readonly string _repoName;
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _reload;
    private int _generation;
    private bool _disposed;
    private string _commitSha = string.Empty;
    private bool _isAvailable = true;
    private string _banner = string.Empty;

    public RepoBrowserViewModel(
        RepoSession session,
        RepoTreeCache cache,
        IRepoBrowserHost host,
        string repoName,
        string reference,
        Func<string, Exception, string>? describeError = null,
        Action<Task>? observeBackground = null)
    {
        _session = session;
        _ops = new RepoTreeOps(session.Runner);
        _cache = cache;
        _host = host;
        _repoName = repoName;
        Reference = reference;
        _describeError = describeError ?? ((summary, _) => summary);
        _observeBackground = observeBackground ?? (_ => { });
        _host.RefsChanged += OnRefsChanged;
        _host.Closed += OnHostClosed;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Raised when the tab of this window closes. The window closes itself.</summary>
    public event Action? CloseRequested;

    public string Reference { get; }

    public string RefText => IsFullSha(Reference) ? Reference[..7] : Reference;

    public string RefTooltip => CommitSha.Length > 0 ? $"{Reference} ({CommitSha})" : Reference;

    public string Title => $"Browse: {_repoName} @ {RefText}";

    public string CommitSha
    {
        get => _commitSha;
        private set
        {
            if (SetField(ref _commitSha, value))
            {
                OnPropertyChanged(nameof(ShortSha));
                OnPropertyChanged(nameof(RefTooltip));
            }
        }
    }

    public string ShortSha => _commitSha.Length > 7 ? _commitSha[..7] : _commitSha;

    public bool IsAvailable
    {
        get => _isAvailable;
        private set => SetField(ref _isAvailable, value);
    }

    public string Banner
    {
        get => _banner;
        private set
        {
            if (SetField(ref _banner, value))
            {
                OnPropertyChanged(nameof(HasBanner));
            }
        }
    }

    public bool HasBanner => _banner.Length > 0;

    public Task InitializeAsync() => RefreshAsync();

    public async Task RefreshAsync()
    {
        if (_disposed)
        {
            return;
        }

        var generation = ++_generation;
        CancelExpansions();
        UpdateTreeHint(isLoading: Rows.Count == 0);
        var previous = _reload;
        var current = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _reload = current;
        CancelAndDispose(previous);
        var token = current.Token;
        try
        {
            var commit = await _ops.ResolveCommitAsync(_session.RepoPath, Reference, token);
            if (generation != _generation)
            {
                return;
            }

            var rows = new List<RepoTreeRow>();
            var root = RootTreeish(commit);
            await AppendChildrenAsync(root, root, string.Empty, 0, rows, token);
            if (generation != _generation)
            {
                return;
            }

            CommitSha = commit;
            IsAvailable = true;
            Banner = string.Empty;
            ReplaceRows(rows);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            if (generation == _generation)
            {
                MarkUnavailable(exception);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _host.RefsChanged -= OnRefsChanged;
        _host.Closed -= OnHostClosed;
        CloseRequested = null;
        CancelAndDispose(_reload);
        _reload = null;
        CancelAndDispose(_lifetime);
        ReleaseTree();
        PropertyChanged = null;
    }

    private void OnRefsChanged()
    {
        if (!_disposed)
        {
            _observeBackground(ReloadIfCommitChangedAsync());
        }
    }

    private void OnHostClosed() => CloseRequested?.Invoke();

    private async Task ReloadIfCommitChangedAsync()
    {
        string commit;
        try
        {
            commit = await _ops.ResolveCommitAsync(_session.RepoPath, Reference, _lifetime.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            if (!_disposed && IsAvailable)
            {
                await RefreshAsync();
            }

            return;
        }

        if (!_disposed && (!IsAvailable || commit != CommitSha))
        {
            await RefreshAsync();
        }
    }

    private void MarkUnavailable(Exception exception)
    {
        if (exception is not GitException && Directory.Exists(_session.RepoPath))
        {
            _describeError("Could not read the files of this ref.", exception);
        }

        IsAvailable = false;
        ReplaceRows([]);
        Banner = Directory.Exists(_session.RepoPath)
            ? $"The ref '{RefText}' was not found."
            : "The repository is not available.";
    }

    private static bool IsExpected(Exception exception) =>
        exception is GitException or IOException or Win32Exception;

    private static bool IsFullSha(string reference) =>
        reference.Length == 40 && reference.All(Uri.IsHexDigit);

    private static void CancelAndDispose(CancellationTokenSource? source)
    {
        if (source is null)
        {
            return;
        }

        try
        {
            source.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        finally
        {
            source.Dispose();
        }
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(name);
        return true;
    }

    private void OnPropertyChanged(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
