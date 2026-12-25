namespace Woodpile.Platform.Instances;

/// <summary>What an attempt to take the lock of one settings folder found.</summary>
public enum SingleInstanceStatus
{
    Acquired,
    AlreadyRunning,
    Unavailable,
}
