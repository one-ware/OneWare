using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;
using Mono.Unix.Native;

namespace OneWare.Debugger.Helpers;

public static class GdbHelper
{
    // PROCESS_CREATE_THREAD | PROCESS_QUERY_INFORMATION | PROCESS_VM_OPERATION | PROCESS_VM_WRITE | PROCESS_VM_READ
    private const uint DebugBreakAccess = 0x0002 | 0x0400 | 0x0008 | 0x0020 | 0x0010;

    /// <summary>
    ///     Halts a program that GDB runs on this machine, so that GDB accepts commands again. On Linux and macOS GDB
    ///     gets the signal of Ctrl+C. On Windows that does not reach a process without a console, so the program
    ///     itself gets a breakpoint, which GDB reports as a stop.
    /// </summary>
    /// <param name="gdbPid">Process of GDB</param>
    /// <param name="inferiorPid">Process of the debugged program, 0 if unknown</param>
    public static bool Interrupt(int gdbPid, int inferiorPid)
    {
        if (!OperatingSystem.IsWindows()) return Syscall.kill(gdbPid, Signum.SIGINT) == 0;

        return inferiorPid > 0 && BreakProcess(inferiorPid);
    }

    [SupportedOSPlatform("windows")]
    private static bool BreakProcess(int pid)
    {
        using var handle = OpenProcess(DebugBreakAccess, false, pid);
        return !handle.IsInvalid && DebugBreakProcess(handle);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DebugBreakProcess(SafeProcessHandle process);
}
