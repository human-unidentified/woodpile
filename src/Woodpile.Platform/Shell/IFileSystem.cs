namespace Woodpile.Platform.Shell;

public interface IFileSystem
{
    bool FileExists(string path);

    bool DirectoryExists(string path);
}
