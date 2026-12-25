namespace Woodpile.Platform.Instances;

/// <summary>The result of <see cref="SingleInstance.WaitForFirstInstanceAsync(string, string?, TimeSpan, Action{int}?, CancellationToken)"/>.</summary>
public sealed record SingleInstanceWaitResult(SingleInstanceWaitStatus Status, SingleInstance? Instance, Exception? Error);
