namespace Woodpile.App.ViewModels;

internal static class SidebarSectionRows
{
    public static (TreeRowsSource<ITreeRow> Rows, RefTreeSection Section) Of(
        RefTreeSection section,
        TreeRowsSource<ITreeRow> branches,
        TreeRowsSource<ITreeRow> remoteBranches,
        TreeRowsSource<ITreeRow> tags) => section switch
        {
            RefTreeSection.Heads => (branches, section),
            RefTreeSection.Remotes => (remoteBranches, section),
            RefTreeSection.Tags => (tags, section),
            _ => throw new ArgumentOutOfRangeException(nameof(section), section, "Unknown sidebar folder section."),
        };
}
