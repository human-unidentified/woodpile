using System.ComponentModel;
using System.Globalization;
using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

/// <summary>One visible line of the file tree.</summary>
public sealed class RepoTreeRow : INotifyPropertyChanged, ITreeRow
{
    private bool _isExpanded;
    private bool _isLoading;

    public RepoTreeRow(TreeEntry entry, string path, int depth)
    {
        Name = entry.Name;
        Path = path;
        Depth = depth;
        Kind = entry.Kind;
        Oid = entry.Oid;
        Size = entry.Size;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; }

    public string Path { get; }

    public string Key => Path;

    public int Depth { get; }

    public TreeEntryKind Kind { get; }

    public string Oid { get; }

    public long? Size { get; }

    public bool IsFolder => Kind == TreeEntryKind.Tree;

    public bool IsSubmodule => Kind == TreeEntryKind.Submodule;

    public string ShortOid => Oid.Length > 7 ? Oid[..7] : Oid;

    public bool ShowFolderIcon => IsFolder;

    public bool ShowFileIcon => !IsFolder;

    public bool ShowCollapsedChevron => IsFolder && !_isExpanded;

    public bool ShowExpandedChevron => IsFolder && _isExpanded;

    public string Details => Kind switch
    {
        TreeEntryKind.Tree => "Folder",
        TreeEntryKind.Submodule => $"Submodule at {ShortOid}",
        TreeEntryKind.Symlink => "Symbolic link",
        _ => Size is { } size ? $"File, {FormatSize(size)}" : "File",
    };

    public string ToolTipText => Path;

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
            OnPropertyChanged(nameof(ShowCollapsedChevron));
            OnPropertyChanged(nameof(ShowExpandedChevron));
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
