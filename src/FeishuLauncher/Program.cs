using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Windows.Wdk.System.Threading;
using Windows.Win32.Foundation;
using Windows.Win32.System.Threading;
using static Windows.Win32.PInvoke;
using static Windows.Win32.Foundation.NTSTATUS;
using static Windows.Win32.System.Diagnostics.Debug.DEBUG_EVENT_CODE;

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
        StartFeishu(folder);
        string app = Path.Combine(folder, "app", "Feishu.exe");
        var awaitingBreakpoint = new HashSet<uint>();
        int live = 0;
        bool entrySeen = false;
        bool sawApp = false;
        bool failed = false;
        do
        {
            Check(WaitForDebugEventEx(out var e, uint.MaxValue));
            var status = DBG_CONTINUE;
            try
            {
                switch (e.dwDebugEventCode)
                {
                    case EXCEPTION_DEBUG_EVENT:
                        if (e.u.Exception.ExceptionRecord.ExceptionCode != STATUS_BREAKPOINT ||
                            e.u.Exception.dwFirstChance == 0 || !awaitingBreakpoint.Remove(e.dwProcessId))
                            status = DBG_EXCEPTION_NOT_HANDLED;
                        break;
                    case CREATE_PROCESS_DEBUG_EVENT:
                        live++;
                        awaitingBreakpoint.Add(e.dwProcessId);
                        var info = e.u.CreateProcessInfo;
                        if (!info.hFile.IsNull) CloseHandle(info.hFile);
                        if (!entrySeen)
                        {
                            entrySeen = true;
                            break;
                        }
                        if (!IsApp(info.hProcess, app)) break;

                        if (IsSelectionService(info.hProcess))
                        {
                            Check(TerminateProcess(info.hProcess, 1));
                            Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} 已拦截划词服务 PID {e.dwProcessId}");
                        }
                        else if (!sawApp)
                        {
                            sawApp = true;
                            Console.WriteLine($"已观察到受管飞书 PID {e.dwProcessId}");
                        }
                        break;
                    case EXIT_PROCESS_DEBUG_EVENT:
                        awaitingBreakpoint.Remove(e.dwProcessId);
                        live--;
                        break;
                    case LOAD_DLL_DEBUG_EVENT:
                        if (!e.u.LoadDll.hFile.IsNull) CloseHandle(e.u.LoadDll.hFile);
                        break;
                }
            }
            catch (Win32Exception error)
            {
                failed = true;
                Console.Error.WriteLine($"PID {e.dwProcessId} 无法检查或拦截，已放行 ({error.NativeErrorCode}) {error.Message}");
            }
            finally
            {
                Check(ContinueDebugEvent(e.dwProcessId, e.dwThreadId, status));
            }
        } while (live > 0);

        if (!sawApp) Console.Error.WriteLine("未观察到飞书运行映像，未确认接管。");
        return sawApp && !failed ? 0 : 1;
    }

    private static unsafe void StartFeishu(string folder)
    {
        string entry = Path.Combine(folder, "Feishu.exe");
        Span<char> command = $"\"{entry}\"\0".ToCharArray();
        var startup = new STARTUPINFOW { cb = (uint)sizeof(STARTUPINFOW) };
        Check(CreateProcess(entry, ref command, null, null, false, PROCESS_CREATION_FLAGS.DEBUG_PROCESS,
            null, folder, startup, out var root));
        CloseHandle(root.hThread);
        CloseHandle(root.hProcess);
        Check(DebugSetProcessKillOnExit(false));
    }

    private static unsafe bool IsApp(HANDLE process, string app)
    {
        const int capacity = 32768;
        uint size = capacity;
        char* path = stackalloc char[capacity];
        Check(QueryFullProcessImageName(process, 0, path, &size));
        return new ReadOnlySpan<char>(path, (int)size).Equals(app, StringComparison.OrdinalIgnoreCase);
    }

    private static unsafe string ReadCommandLine(HANDLE process)
    {
        // UNICODE_STRING.Length is a byte count and excludes the trailing null.
        var buffer = GC.AllocateUninitializedArray<byte>(sizeof(UNICODE_STRING) + ushort.MaxValue + 1);
        fixed (byte* data = buffer)
        {
            var status = Windows.Wdk.PInvoke.NtQueryInformationProcess(process,
                PROCESSINFOCLASS.ProcessCommandLineInformation, data, (uint)buffer.Length, null);
            if (status.Value < 0)
                throw new Win32Exception(status.Value, $"读取命令行失败 NTSTATUS {status}");

            var command = *(UNICODE_STRING*)data;
            return new string(command.Buffer.Value, 0, command.Length / sizeof(char));
        }
    }

    private static unsafe bool IsSelectionService(HANDLE process)
    {
        var argv = CommandLineToArgv(ReadCommandLine(process), out int count);
        Check(argv != null);
        try
        {
            bool utility = false, selection = false;
            for (int i = 1; i < count; i++)
            {
                ReadOnlySpan<char> arg = argv[i].AsSpan();
                utility |= arg is "--type=utility";
                selection |= arg is "--utility-sub-type=text_picker.selection.mojom.SelectionService";
            }
            return utility && selection;
        }
        finally
        {
            LocalFree((HLOCAL)argv);
        }
    }

    private static void Check(bool success)
    {
        if (!success) throw new Win32Exception(Marshal.GetLastPInvokeError());
    }
}
