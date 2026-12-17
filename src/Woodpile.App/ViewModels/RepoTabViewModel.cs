using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Core.Ops;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel : ViewModelBase
{
    public RepoTabViewModel(RepoSession session)
    {
        Session = session;
        var trimmed = session.RepoPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        Title = string.IsNullOrEmpty(name) ? session.RepoPath : name;
    }

    public RepoSession Session { get; }

    public string Title { get; }

    public string RepoPath => Session.RepoPath;

    [ObservableProperty]
    private string _branchName = string.Empty;

    [ObservableProperty]
    private string _upstream = string.Empty;

    [ObservableProperty]
    private int _ahead;

    [ObservableProperty]
    private int _behind;

    [ObservableProperty]
    private string _changesSummary = "0 changed files";
}
