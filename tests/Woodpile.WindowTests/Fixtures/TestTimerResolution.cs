using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Woodpile.WindowTests.Fixtures;

/// <summary>Task.Delay(2) waits about 16 ms on Windows without a 1 ms system timer resolution.</summary>
internal static class TestTimerResolution
{
    [ModuleInitializer]
    internal static void UseOneMillisecondTimers()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        _ = BeginPeriod(1);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => _ = EndPeriod(1);
    }

    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    private static extern uint BeginPeriod(uint milliseconds);

    [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")]
    private static extern uint EndPeriod(uint milliseconds);
}
