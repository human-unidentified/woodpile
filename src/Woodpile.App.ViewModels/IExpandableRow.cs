using System.ComponentModel;

namespace Woodpile.App.ViewModels;

/// <summary>A row that can be a folder with a chevron.</summary>
public interface IExpandableRow : ITreeRow, INotifyPropertyChanged
{
    bool IsFolder { get; }

    bool IsExpanded { get; }

    /// <summary>What a click on the chevron does: Expand or Collapse.</summary>
    string ToggleText { get; }

    /// <summary>The name of the chevron for screen readers.</summary>
    string ToggleName { get; }
}
