namespace Woodpile.Core.Infra;

public interface IFileSystem
{
    bool FileExists(string path);
}
