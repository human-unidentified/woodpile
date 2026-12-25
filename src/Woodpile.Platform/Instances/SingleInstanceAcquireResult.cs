namespace Woodpile.Platform.Instances;

/// <summary>The result of <see cref="SingleInstance.TryAcquire(string)"/>. <c>Error</c> is set only for <see cref="SingleInstanceStatus.Unavailable"/>.</summary>
public sealed record SingleInstanceAcquireResult(SingleInstanceStatus Status, SingleInstance? Instance, Exception? Error);
