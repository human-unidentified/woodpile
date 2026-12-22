namespace Woodpile.App.ViewModels;

public interface ITreeRow
{
    /// <summary>Unique in its list.</summary>
    string Key { get; }

    int Depth { get; }
}
