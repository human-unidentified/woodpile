namespace Woodpile.App.ViewModels;

/// <summary>A stop that can say what it means for the user. The progress sheet shows the message.</summary>
public sealed class OperationStoppedException(string message, Exception inner) : OperationCanceledException(message, inner);
