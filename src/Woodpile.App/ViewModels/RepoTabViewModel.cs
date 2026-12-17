using CommunityToolkit.Mvvm.ComponentModel;

namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel : ViewModelBase
{
    public RepoTabViewModel(string title)
    {
        Title = title;
    }

    public string Title { get; }

    [ObservableProperty]
    private string _branchName = "main";

    [ObservableProperty]
    private string _upstream = "origin/main";

    [ObservableProperty]
    private int _ahead;

    [ObservableProperty]
    private int _behind;

    [ObservableProperty]
    private string _repoPath = string.Empty;

    [ObservableProperty]
    private string _changesSummary = "0 changed files";
}
