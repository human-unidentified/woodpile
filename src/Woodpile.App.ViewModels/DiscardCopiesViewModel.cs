using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels;

/// <summary>The discard copies that stayed in the git folder of a tab.</summary>
public sealed partial class DiscardCopiesViewModel(string gitDir) : ViewModelBase
{
    private int _generation;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCopies))]
    [NotifyPropertyChangedFor(nameof(ButtonText))]
    private IReadOnlyList<DiscardCopy> _copies = [];

    public bool HasCopies => Copies.Count > 0;

    public string ButtonText => Copies.Count == 1 ? "1 discard copy" : $"{Copies.Count} discard copies";

    public async Task RefreshAsync()
    {
        var generation = ++_generation;
        var copies = await Task.Run(() => DiscardCopyOps.Read(gitDir));
        // A newer read wins.
        if (generation == _generation)
        {
            Copies = copies;
        }
    }
}
