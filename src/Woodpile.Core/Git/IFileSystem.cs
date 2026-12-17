namespace Woodpile.Core.Git;

public interface IFileSystem
{
    bool FileExists(string path);
}
