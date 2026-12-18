namespace Woodpile.Core.Infra;

public interface IPlatformShell
{
    void OpenFolder(string path);

    void OpenInVsCode(string path, string? command = null);

    void OpenTerminal(string path, string? command = null);
}
