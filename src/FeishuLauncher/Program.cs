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

namespace FeishuLauncher;

/// <summary>
/// 通过 Windows 调试 API 启动飞书，并在划词服务进程创建时将其终止。
/// </summary>
internal static class Program
{
    private static int Main()
    {
        if (Console.IsOutputRedirected)
        {
            Console.OutputEncoding = Encoding.UTF8;
        }

        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Feishu");
        try
        {
            var existing = Process.GetProcessesByName("Feishu");
            foreach (var process in existing)
            {
                process.Dispose();
            }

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

    /// <summary>
    /// 启动 <paramref name="folder"/> 下的 <c>Feishu.exe</c>，并运行调试事件循环直到所有受调试进程退出。
    /// </summary>
    /// <param name="folder">飞书安装根目录，包含入口 <c>Feishu.exe</c> 与 <c>app\Feishu.exe</c>。</param>
    /// <returns>若观察到目标飞书运行映像且拦截过程未发生错误，则返回 <c>0</c>；否则返回 <c>1</c>。</returns>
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
                        // 仅吞掉每个受调试进程的初始加载器断点；其余异常原样交还目标进程，避免干扰其自身异常处理。
                        if (e.u.Exception.ExceptionRecord.ExceptionCode != STATUS_BREAKPOINT ||
                            e.u.Exception.dwFirstChance == 0 ||
                            !awaitingBreakpoint.Remove(e.dwProcessId))
                        {
                            status = DBG_EXCEPTION_NOT_HANDLED;
                        }
                        break;
                    case CREATE_PROCESS_DEBUG_EVENT:
                        live++;
                        awaitingBreakpoint.Add(e.dwProcessId);
                        var info = e.u.CreateProcessInfo;
                        // hFile 句柄归调试器所有，需由调试器关闭；hProcess 和 hThread 会在进程退出时由系统关闭。
                        if (!info.hFile.IsNull)
                        {
                            CloseHandle(info.hFile);
                        }

                        if (!entrySeen)
                        {
                            entrySeen = true;
                            break;
                        }

                        if (!IsApp(info.hProcess, app))
                        {
                            break;
                        }

                        if (IsSelectionService(info.hProcess))
                        {
                            Check(TerminateProcess(info.hProcess, 1));
                            Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} 已拦截划词服务 PID {e.dwProcessId}");
                        }
                        else if (!sawApp)
                        {
                            sawApp = true;
                            Console.WriteLine($"已观察到飞书运行映像 PID {e.dwProcessId}");
                        }
                        break;
                    case EXIT_PROCESS_DEBUG_EVENT:
                        awaitingBreakpoint.Remove(e.dwProcessId);
                        live--;
                        break;
                    case LOAD_DLL_DEBUG_EVENT:
                        if (!e.u.LoadDll.hFile.IsNull)
                        {
                            CloseHandle(e.u.LoadDll.hFile);
                        }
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

        if (!sawApp)
        {
            Console.Error.WriteLine("未观察到飞书运行映像，未确认接管。");
        }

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
        // 允许关闭启动器窗口而不终止受调试的飞书进程树。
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
        // UNICODE_STRING.Length 以字节计数，且不包含末尾的空字符。
        var buffer = GC.AllocateUninitializedArray<byte>(sizeof(UNICODE_STRING) + ushort.MaxValue + 1);
        fixed (byte* data = buffer)
        {
            var status = Windows.Wdk.PInvoke.NtQueryInformationProcess(process,
                PROCESSINFOCLASS.ProcessCommandLineInformation, data, (uint)buffer.Length, null);
            if (status.Value < 0)
            {
                throw new Win32Exception(status.Value, $"读取命令行失败 NTSTATUS {status}");
            }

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
            bool utility = false;
            bool selection = false;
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
        if (!success)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
    }
}
