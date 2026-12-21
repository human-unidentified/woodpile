using System.ComponentModel;
using System.Diagnostics;

namespace Woodpile.Platform.Processes;

public static class ProcessExtensions
{
    public static void TryKill(this Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or AggregateException or NotSupportedException)
        {
        }
    }
}
