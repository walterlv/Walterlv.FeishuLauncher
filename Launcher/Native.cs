using System.Runtime.InteropServices;
using System.Text;

internal static class Native
{
    // Win64 DEBUG_EVENT. The union begins at offset 16.
    [StructLayout(LayoutKind.Explicit, Size = 176)]
    internal struct DebugEvent
    {
        [FieldOffset(0)] internal uint Code;
        [FieldOffset(4)] internal uint ProcessId;
        [FieldOffset(8)] internal uint ThreadId;
        [FieldOffset(16)] internal nint File;
        [FieldOffset(24)] internal nint Process;
        [FieldOffset(16)] internal uint ExceptionCode;
        [FieldOffset(168)] internal uint FirstChance;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ProcessInfo
    {
        internal nint Process, Thread;
        internal uint ProcessId, ThreadId;
    }

    [StructLayout(LayoutKind.Sequential, Size = 104)]
    internal struct StartupInfo { internal int Size; }

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern bool CreateProcessW(string application, StringBuilder command, nint processAttributes,
        nint threadAttributes, bool inherit, uint flags, nint environment, string directory,
        ref StartupInfo startup, out ProcessInfo info);

    [DllImport("kernel32", SetLastError = true)]
    internal static extern bool DebugSetProcessKillOnExit(bool kill);

    [DllImport("kernel32", SetLastError = true)]
    internal static extern bool WaitForDebugEventEx(out DebugEvent evt, uint timeout);

    [DllImport("kernel32", SetLastError = true)]
    internal static extern bool ContinueDebugEvent(uint process, uint thread, uint status);

    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern bool QueryFullProcessImageNameW(nint process, uint flags, StringBuilder path, ref int size);

    [DllImport("ntdll")]
    internal static extern int NtQueryInformationProcess(nint process, int kind, nint buffer, int size, out int length);

    [DllImport("shell32", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern nint CommandLineToArgvW(string command, out int count);

    [DllImport("kernel32")]
    internal static extern nint LocalFree(nint memory);

    [DllImport("kernel32", SetLastError = true)]
    internal static extern bool TerminateProcess(nint process, uint code);

    [DllImport("kernel32")]
    internal static extern bool CloseHandle(nint handle);
}
