# 测试说明

项目自带一套独立的进程树模拟测试，无需干扰日常使用的飞书；也可以在装有飞书的机器上进行实机对照验证。

## 自动测试

需要 Windows x64 和 .NET 10 SDK，在仓库根目录执行：

```powershell
dotnet build -c Release
.\artifacts\bin\FeishuLauncher.Tests\release\FeishuLauncher.Tests.exe
```

测试程序会在临时目录中模拟飞书的进程树行为（包括入口进程提前退出、多代子进程、服务被终止后连续拉起等），覆盖精确匹配拦截、相似参数放行、其他可执行文件放行以及正常渲染进程不受影响等场景。

运行通过后会输出三轮 `PASS` 以及每轮结束时的句柄数，退出码为 `0`。

## Native AOT 测试

如果本机已配置好[从源码构建](../README.md#从源码构建)所需的编译工具，可以将同一套测试发布为原生程序运行：

```powershell
dotnet publish tests/FeishuLauncher.Tests -c Release -r win-x64 -p:PublishAot=true
.\artifacts\publish\FeishuLauncher.Tests\release_win-x64\FeishuLauncher.Tests.exe
```

## 实机对照

实机验证前，请确保飞书设置中的划词开关处于开启状态。每次切换启动方式前，都要从系统托盘彻底退出飞书，避免复用到已有实例。

1. **确认基线**：直接运行 `%LOCALAPPDATA%\Feishu\Feishu.exe`，在支持划词的应用中拖选普通文字，确认划词弹窗和 `SelectionService` 进程都会出现。如果直接启动时本身就无法触发划词，后续对照便无法确认拦截效果。
2. **验证拦截**：彻底退出飞书后，通过 `FeishuLauncher.exe` 启动，在同一应用中拖选相同文字，确认启动器窗口打印了拦截日志，且未弹出划词菜单。
3. **验证重复触发**：再次拖选文字，确认服务按需重启时仍会被拦截；停止操作后观察片刻，确认没有出现密集重试。
