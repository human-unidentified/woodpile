namespace Woodpile.App.ViewModels;

/// <summary>The payload file, metadata file and their identities for one opened copy.</summary>
public sealed record OpenedCopyFile(
    string Folder,
    string PayloadPath,
    string MetadataPath,
    FileContentIdentity Payload,
    FileContentIdentity? Metadata = null,
    string? Token = null);
