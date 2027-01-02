namespace Woodpile.App.ViewModels;

/// <summary>The first commit that the user sees and its distance from the top of the list. Null stands for the top of the list.</summary>
public readonly record struct HistoryPlace(string Sha, double Y);
