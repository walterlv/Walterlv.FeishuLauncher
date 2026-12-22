using System.Diagnostics;

const string type = "--type=utility";
const string service = "--utility-sub-type=text_picker.selection.mojom.SelectionService";
string exe = Environment.ProcessPath!;
if (args.Length > 0 && args[0] == "probe")
{
    File.WriteAllText(args[1], "ran");
    return 0;
}

if (Path.GetFileName(exe) == "Feishu.exe")
{
    if (args.Length == 0)
    {
        using var child = Start(Path.Combine(AppContext.BaseDirectory, "app", "Feishu.exe"), "main");
        return 0;
    }

    Thread.Sleep(200);
    Probe(exe, false, type, service + "Extra");
    Probe(exe, false, "--type=renderer", service);
    Probe(exe, false, type, "prefix " + service);
    Probe(exe, false, type, "--utility-sub-type=network.mojom.NetworkService");
    Probe(exe, false, "--type=Utility", service);
    Probe(Path.Combine(AppContext.BaseDirectory, "FeishuLauncher.Tests.exe"), false, type, service);
    for (int i = 0; i < 5; i++)
    {
        Probe(exe, true, service, type);
    }
    Probe(exe, false, "--type=renderer");
    File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "passed"), "ok");
    return 0;
}

var folder = Directory.CreateTempSubdirectory("launcher test ");
try
{
    var app = folder.CreateSubdirectory("app");
    foreach (var dir in new[] { folder, app })
    {
        foreach (var file in Directory.GetFiles(AppContext.BaseDirectory))
        {
            File.Copy(file, Path.Combine(dir.FullName, Path.GetFileName(file)));
        }
        File.Copy(exe, Path.Combine(dir.FullName, "Feishu.exe"));
    }
    using var self = Process.GetCurrentProcess();
    for (int i = 0; i < 3; i++)
    {
        string passed = Path.Combine(app.FullName, "passed");
        File.Delete(passed);
        if (FeishuLauncher.Program.Run(folder.FullName) != 0 || !File.Exists(passed))
        {
            return 1;
        }
        self.Refresh();
        Console.WriteLine($"PASS {i + 1}, handles {self.HandleCount}");
    }
    return 0;
}
finally
{
    // 最后一个调试退出事件可能早于可执行文件映像句柄的释放。
    for (int retry = 0; ; retry++)
    {
        try
        {
            folder.Delete(true);
            break;
        }
        catch (UnauthorizedAccessException) when (retry < 10)
        {
            Thread.Sleep(50);
        }
    }
}

static Process Start(string image, params string[] arguments)
{
    var info = new ProcessStartInfo(image) { UseShellExecute = false };
    foreach (string argument in arguments)
    {
        info.ArgumentList.Add(argument);
    }
    return Process.Start(info)!;
}

static void Probe(string image, bool blocked, params string[] arguments)
{
    string marker = Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString());
    var timer = Stopwatch.StartNew();
    using var child = Start(image, ["probe", marker, .. arguments]);
    if (!child.WaitForExit(10000) || child.ExitCode != (blocked ? 1 : 0) || File.Exists(marker) == blocked)
    {
        throw new Exception($"Unexpected result for {string.Join(' ', arguments)}");
    }
    if (blocked)
    {
        Console.WriteLine($"Parent observed exit after {timer.ElapsedMilliseconds} ms");
    }
}
