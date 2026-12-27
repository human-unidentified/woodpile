using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

/// <summary>One request to open Browse files at a fixed ref, optionally on a tree node and pane.</summary>
public sealed record BrowserOpenRequest(
    BrowserReference Reference,
    string? Path = null,
    TreeEntryKind? Kind = null,
    BrowserDetailMode Mode = BrowserDetailMode.Contents);
