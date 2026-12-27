using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

internal sealed record BrowserNavigationRequest(
    BrowserReference Reference,
    string Path,
    TreeEntryKind? Kind,
    int Mode,
    long Version);
