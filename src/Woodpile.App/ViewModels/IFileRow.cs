namespace Woodpile.App.ViewModels;

/// <summary>A file in a changed-files list. The list and Changes can show it with one template.</summary>
public interface IFileRow : ITreeRow
{
    string Text { get; }

    string Tooltip { get; }

    bool IsInTree { get; }

    /// <summary>The list of Changes of the row. Null for a row without a check box.</summary>
    bool? IsStaged { get; }

    string CheckName { get; }

    string StatusText { get; }

    bool IsAdded { get; }

    bool IsModified { get; }

    bool IsDeleted { get; }

    bool IsRenamed { get; }
}
