using Avalonia.Media;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Flows;

namespace Woodpile.App.Views;

internal static class StashMenu
{
    public static void Fill(MenuBuilder menu, StashFlow stashes, RepoTabViewModel tab, StashItem entry, IBrush? danger)
    {
        menu.Item("Show changes", () => stashes.ShowDiffAsync(tab, entry));
        menu.Item("Restore file…", () => stashes.RestoreFileAsync(tab, entry));
        menu.Separator();
        menu.Item("Apply", () => stashes.ApplyAsync(tab, entry));
        menu.Item("Pop", () => stashes.PopAsync(tab, entry));
        menu.Separator();
        menu.Item("Drop…", () => stashes.DropAsync(tab, entry), foreground: danger);
    }
}
