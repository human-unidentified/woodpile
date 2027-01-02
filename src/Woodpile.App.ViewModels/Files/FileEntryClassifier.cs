namespace Woodpile.App.ViewModels;

/// <summary>Classifies files without blocking, so a FIFO or device file never hangs the UI thread.</summary>
public static class FileEntryClassifier
{
    public static bool IsRegularFile(string path)
    {
        using var stream = FileSystemIdentity.OpenRegularFileRead(path);
        return stream is not null;
    }
}
