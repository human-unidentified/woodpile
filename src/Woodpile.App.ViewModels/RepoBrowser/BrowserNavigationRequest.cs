using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

internal sealed record BrowserNavigationRequest(
    BrowserReference Reference,
    string Path,
    TreeEntryKind? Kind,
    BrowserDetailMode Mode,
    long Version);
