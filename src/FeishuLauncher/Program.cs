using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using static Native;

internal static class Launcher
{
    private static int Main()
    {
        if (Console.IsOutputRedirected) Console.OutputEncoding = Encoding.UTF8;
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Feishu");
        try
        {
            var existing = Process.GetProcessesByName("Feishu");
            foreach (var process in existing) process.Dispose();
            if (existing.Length > 0)
            {
                Console.Error.WriteLine("检测到已有飞书进程，未接管。请从托盘退出飞书后重新运行启动器。");
                return 2;
            }

            Console.WriteLine("请保持此窗口运行。关闭窗口后将停止拦截。");
            return Run(folder);
        }
        catch (Win32Exception error)
        {
            Console.Error.WriteLine($"启动或调试失败 ({error.NativeErrorCode}) {error.Message}");
            return 1;
        }
    }

    internal static int Run(string folder)
    {
        const uint DebugProcess = 1;
        string entry = Path.Combine(folder, "Feishu.exe");
        string app = Path.Combine(folder, "app", "Feishu.exe");
        var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>() };
        Check(CreateProcessW(entry, new StringBuilder($"\"{entry}\""), 0, 0, false, DebugProcess,
            0, folder, ref startup, out var root));
        CloseHandle(root.Thread);
        CloseHandle(root.Process);
        Check(DebugSetProcessKillOnExit(false));

        const uint Continue = 0x10002, NotHandled = 0x80010001;
        var awaitingBreakpoint = new HashSet<uint>();
        int live = 0;
        bool entrySeen = false;
        bool sawApp = false;
        bool failed = false;
        do
        {
            Check(WaitForDebugEventEx(out var e, uint.MaxValue));
            uint status = Continue;
            try
            {
                switch (e.Code)
                {
                    case 1: // EXCEPTION_DEBUG_EVENT
                        if (e.ExceptionCode != 0x80000003 || e.FirstChance == 0 || !awaitingBreakpoint.Remove(e.ProcessId))
                            status = NotHandled;
                        break;
                    case 3: // CREATE_PROCESS_DEBUG_EVENT
                        live++;
                        awaitingBreakpoint.Add(e.ProcessId);
                        if (e.File != 0) CloseHandle(e.File);
                        if (!entrySeen)
                        {
                            entrySeen = true;
                            break;
                        }
                        if (!IsApp(e.Process, app)) break;

                        if (IsSelectionService(e.Process))
                        {
                            Check(TerminateProcess(e.Process, 1));
                            Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} 已拦截划词服务 PID {e.ProcessId}");
                        }
                        else if (!sawApp)
                        {
                            sawApp = true;
                            Console.WriteLine($"已观察到受管飞书 PID {e.ProcessId}");
                        }
                        break;
                    case 5: // EXIT_PROCESS_DEBUG_EVENT
                        awaitingBreakpoint.Remove(e.ProcessId);
                        live--;
                        break;
                    case 6: // LOAD_DLL_DEBUG_EVENT
                        if (e.File != 0) CloseHandle(e.File);
                        break;
                }
            }
            catch (Win32Exception error)
            {
                failed = true;
                Console.Error.WriteLine($"PID {e.ProcessId} 无法检查或拦截，已放行 ({error.NativeErrorCode}) {error.Message}");
            }
            finally
            {
                Check(ContinueDebugEvent(e.ProcessId, e.ThreadId, status));
            }
        } while (live > 0);

        if (!sawApp) Console.Error.WriteLine("未观察到飞书运行映像，未确认接管。");
        return sawApp && !failed ? 0 : 1;
    }

    private static bool IsApp(nint process, string app)
    {
        int size = 32768;
        var path = new StringBuilder(size);
        Check(QueryFullProcessImageNameW(process, 0, path, ref size));
        return app.Equals(path.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSelectionService(nint process)
    {
        // ProcessCommandLineInformation returns a local UNICODE_STRING followed by its text.
        const int ProcessCommandLineInformation = 60;
        const int size = 65536 + 16;
        nint buffer = Marshal.AllocHGlobal(size);
        try
        {
            int result = NtQueryInformationProcess(process, ProcessCommandLineInformation, buffer, size, out _);
            if (result < 0) throw new Win32Exception(result, $"读取命令行失败 NTSTATUS 0x{result:X8}");
            int length = (ushort)Marshal.ReadInt16(buffer) / 2;
            string command = Marshal.PtrToStringUni(Marshal.ReadIntPtr(buffer, 8), length);
            nint argv = CommandLineToArgvW(command, out int count);
            Check(argv != 0);
            try
            {
                bool utility = false, selection = false;
                for (int i = 1; i < count; i++)
                {
                    string? arg = Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size));
                    utility |= arg == "--type=utility";
                    selection |= arg == "--utility-sub-type=text_picker.selection.mojom.SelectionService";
                }
                return utility && selection;
            }
            finally { LocalFree(argv); }
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static void Check(bool success)
    {
        if (!success) throw new Win32Exception(Marshal.GetLastWin32Error());
    }
}
