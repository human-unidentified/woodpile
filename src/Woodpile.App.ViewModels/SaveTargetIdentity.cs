namespace Woodpile.App.ViewModels;

/// <summary>The state of an existing save target when the user confirmed the overwrite.</summary>
public sealed record SaveTargetIdentity(long Length, DateTime LastWriteTimeUtc, DateTime CreationTimeUtc);
