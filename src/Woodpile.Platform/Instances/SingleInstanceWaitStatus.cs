namespace Woodpile.Platform.Instances;

/// <summary>How a start that waits for the first window ended.</summary>
public enum SingleInstanceWaitStatus
{
    /// <summary>The first window answered "ok". This process ends.</summary>
    Sent,

    /// <summary>No answer before the limit. This process shows a message and ends.</summary>
    NoAnswer,

    /// <summary>The lock is free now. This process is the first window.</summary>
    Acquired,

    /// <summary>The settings folder cannot be locked. This process starts without a lock.</summary>
    Unavailable,
}
