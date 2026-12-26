namespace Woodpile.App.ViewModels;

/// <summary>One step of <see cref="OperationRunner.RunStepsAsync"/>.</summary>
/// <param name="Optional">A failure after the point of no return is a warning, and the next steps run.</param>
public sealed record OperationStep(string Label, Func<CancellationToken, Task> Execute, bool Optional);
