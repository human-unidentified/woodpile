using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels;

public sealed partial class RepoBrowserViewModel
{
    [SuppressMessage("Usage", "CA2213", Justification = "The load that gets the source disposes it when it ends. Dispose only cancels it.")]
    private CancellationTokenSource? _lastChangeCancellation;
    private bool _isShallowForLastChange;
    private bool _lastModifiedUnsupported;

    internal Func<string, string, CancellationToken, Task<IReadOnlyDictionary<string, LastChange>>>? LastChangeSource { get; set; }

    public bool ShowLastChangeColumn => _dependencies?.SupportsLastModified == true
        && !_isShallowForLastChange && !_lastModifiedUnsupported && _isContentsFolder && HasContentsEntries;

    private void StartLastChange(string directory, List<RepoTreeRow> rows, int generation)
    {
        if (_lastModifiedUnsupported)
        {
            SetLastChangeUnavailable();
            return;
        }

        _isShallowForLastChange = false;
        OnPropertyChanged(nameof(ShowLastChangeColumn));
        if (_dependencies?.SupportsLastModified != true || rows.Count == 0)
        {
            return;
        }

        foreach (var row in rows)
        {
            row.BeginLastChangeLoading();
        }

        var source = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _lastChangeCancellation = source;
        var commit = _commitSha;
        var referenceGeneration = _publicationVersion;
        _observeChild(LoadLastChangeAsync(directory, rows, commit, generation, referenceGeneration, source));
    }

    private async Task LoadLastChangeAsync(
        string directory, List<RepoTreeRow> rows, string commit, int generation, long referenceGeneration,
        CancellationTokenSource source)
    {
        var token = source.Token;
        try
        {
            var ops = new LastModifiedOps(_session.Runner);
            if (LastChangeSource is null)
            {
                var shallow = await ops.IsShallowAsync(_session.RepoPath, token);
                if (!IsCurrentContents(generation, token) || referenceGeneration != _publicationVersion)
                {
                    return;
                }

                if (shallow)
                {
                    _isShallowForLastChange = true;
                    HideLastChange(rows);
                    return;
                }
            }

            var read = LastChangeSource ?? ((string sha, string path, CancellationToken ct) =>
                ops.ReadAsync(_session.RepoPath, sha, path, ct));
            var changes = await read(commit, directory, token).WaitAsync(token);
            if (!IsCurrentContents(generation, token) || referenceGeneration != _publicationVersion)
            {
                return;
            }

            if (changes.Count != rows.Count || rows.Any(row => !changes.ContainsKey(row.Path)))
            {
                throw new InvalidDataException("Last-modified entries do not match the folder contents.");
            }

            foreach (var row in rows)
            {
                var change = changes[row.Path];
                row.SetLastChange(change.Subject, change.AuthorDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (IsContentsError(exception) || exception is InvalidDataException or FormatException or DecoderFallbackException)
        {
            if (IsCurrentContents(generation, token) && referenceGeneration == _publicationVersion)
            {
                _describeError("Last change is unavailable for this folder.", exception);
                if (exception is GitException git && IsUnsupportedLastModified(git))
                {
                    _lastModifiedUnsupported = true;
                    HideLastChange(rows);
                    return;
                }

                foreach (var row in rows)
                {
                    row.ClearLastChange();
                }

                SetLastChangeUnavailable();
            }
        }
        finally
        {
            if (ReferenceEquals(_lastChangeCancellation, source))
            {
                _lastChangeCancellation = null;
            }

            source.Dispose();
        }
    }

    private static bool IsUnsupportedLastModified(GitException exception) =>
        exception.Arguments.Contains("last-modified")
        && (exception.StandardError.Contains("not a git command", StringComparison.OrdinalIgnoreCase)
            || exception.StandardError.Contains("unknown option", StringComparison.OrdinalIgnoreCase)
            || exception.StandardError.Contains("unknown switch", StringComparison.OrdinalIgnoreCase)
            || exception.StandardError.Contains("unrecognized option", StringComparison.OrdinalIgnoreCase));

    private void HideLastChange(IEnumerable<RepoTreeRow> rows)
    {
        foreach (var row in rows)
        {
            row.ShowLastChange = false;
            row.ClearLastChange();
        }

        OnPropertyChanged(nameof(ShowLastChangeColumn));
        SetLastChangeUnavailable();
    }

    private void SetLastChangeUnavailable()
    {
        _contentsNotice = "Last change is unavailable for this folder.";
        OnPropertyChanged(nameof(ContentsNotice));
        OnPropertyChanged(nameof(HasContentsNotice));
    }

    private void CancelLastChange()
    {
        var source = _lastChangeCancellation;
        _lastChangeCancellation = null;
        if (source is not null)
        {
            try
            {
                source.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            foreach (var row in _contentsEntries)
            {
                if (row.IsLastChangeLoading)
                {
                    row.ClearLastChange();
                }
            }
        }
    }
}
