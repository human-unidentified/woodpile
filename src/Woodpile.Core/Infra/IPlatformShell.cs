namespace Woodpile.Core.Infra;

public interface IPlatformShell
{
    void OpenFolder(string path);

    void OpenInVsCode(string path);

    void OpenTerminal(string path);
}
