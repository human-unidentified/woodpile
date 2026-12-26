namespace Woodpile.App.ViewModels;

public partial class RepoTabViewModel
{
    public FileHistoryViewModel FileHistory { get; }

    public bool IsFileHistoryView => FileHistory.IsOpen;
}
