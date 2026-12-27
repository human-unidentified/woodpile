namespace Woodpile.App.ViewModels;

/// <summary>One line and a character range to bring into view in the text contents.</summary>
public sealed record RepoContentsScrollTarget(int Line, int Column, int Length);
