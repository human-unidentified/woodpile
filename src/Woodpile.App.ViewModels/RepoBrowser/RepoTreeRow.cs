using System.ComponentModel;
using System.Globalization;
using Woodpile.Git.Model;
using Woodpile.Platform.Text;

namespace Woodpile.App.ViewModels;

/// <summary>One visible line of the file tree.</summary>
public sealed class RepoTreeRow : IExpandableRow
{
    private bool _isExpanded;
    private bool _isLoading;
    private bool _isLastChangeLoading;
    private bool _showLastChange;
    private string _lastChange = string.Empty;
    private string _lastChangeSubject = string.Empty;
    private string _lastChangeDate = string.Empty;

    public RepoTreeRow(TreeEntry entry, string path, int depth)
    {
        Name = entry.Name;
        Path = path;
        Depth = depth;
        Kind = entry.Kind;
        Oid = entry.Oid;
        Size = entry.Size;
        Mode = entry.Mode;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; }

    public string Path { get; }

    public string Key => Path;

    public int Depth { get; }

    public TreeEntryKind Kind { get; }

    public string Oid { get; }

    public string Mode { get; }

    public long? Size { get; }

    public bool IsFolder => Kind == TreeEntryKind.Tree;

    public bool IsSubmodule => Kind == TreeEntryKind.Submodule;

    public string ShortOid => ShaText.ShortSha(Oid);

    public bool ShowFolderIcon => IsFolder;

    public bool ShowFileIcon => !IsFolder;

    public string Details => Kind switch
    {
        TreeEntryKind.Tree => "Folder",
        TreeEntryKind.Submodule => $"Submodule at {ShortOid}",
        TreeEntryKind.Symlink => "Symbolic link",
        _ => Size is { } size ? $"File, {FormatSize(size)}" : "File",
    };

    public string ToolTipText => Path;

    public bool ShowLastChange
    {
        get => _showLastChange;
        internal set
        {
            if (_showLastChange != value)
            {
                _showLastChange = value;
                OnPropertyChanged(nameof(ShowLastChange));
            }
        }
    }

    public string LastChange => _lastChange;

    public string LastChangeSubject => _lastChangeSubject;

    public string LastChangeDate => _lastChangeDate;

    public string LastChangeDisplay => _lastChangeDate.Length == 0 ? _lastChangeSubject : $"{_lastChangeDate} · {_lastChangeSubject}";

    public bool IsLastChangeLoading => _isLastChangeLoading;

    internal void BeginLastChangeLoading()
    {
        ShowLastChange = true;
        SetLastChangeLoading(true);
        SetLastChangeText("Loading…", string.Empty);
    }

    internal void SetLastChange(string subject, string date)
    {
        SetLastChangeLoading(false);
        SetLastChangeText(subject, date);
    }

    internal void ClearLastChange()
    {
        SetLastChangeLoading(false);
        SetLastChangeText(string.Empty, string.Empty);
    }

    private void SetLastChangeLoading(bool value)
    {
        if (_isLastChangeLoading == value)
        {
            return;
        }

        _isLastChangeLoading = value;
        OnPropertyChanged(nameof(IsLastChangeLoading));
    }

    private void SetLastChangeText(string subject, string date)
    {
        _lastChangeSubject = subject;
        _lastChangeDate = date;
        _lastChange = date.Length == 0 ? subject : $"{subject} · {date}";
        OnPropertyChanged(nameof(LastChangeSubject));
        OnPropertyChanged(nameof(LastChangeDate));
        OnPropertyChanged(nameof(LastChangeDisplay));
        OnPropertyChanged(nameof(LastChange));
    }

    public string ToggleText => _isExpanded ? "Collapse" : "Expand";

    public string ToggleName => $"{ToggleText} {Name}";

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value)
            {
                return;
            }

            _isExpanded = value;
            OnPropertyChanged(nameof(IsExpanded));
            OnPropertyChanged(nameof(ToggleText));
            OnPropertyChanged(nameof(ToggleName));
        }
    }

    public bool IsLoading
    {
        get => _isLoading;
        set
        {
            if (_isLoading == value)
            {
                return;
            }

            _isLoading = value;
            OnPropertyChanged(nameof(IsLoading));
        }
    }

    public static string FormatSize(long bytes)
    {
        const double Kilo = 1024;
        return bytes switch
        {
            < 1024 => $"{bytes} B",
            < 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / Kilo:0.#} KB"),
            < 1024L * 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / (Kilo * Kilo):0.#} MB"),
            _ => string.Create(CultureInfo.InvariantCulture, $"{bytes / (Kilo * Kilo * Kilo):0.#} GB"),
        };
    }

    private void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
