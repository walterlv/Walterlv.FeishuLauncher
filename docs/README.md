# 验证飞书启动器

## 可控测试

在 Windows x64 上使用 .NET 10 或更高版本的 SDK，从仓库根目录运行。测试需要 .NET 10 运行时，无需退出日常使用的飞书。

```powershell
dotnet build -c Release
.\artifacts\bin\FeishuLauncher.Tests\release\FeishuLauncher.Tests.exe
```

测试程序在临时目录模拟入口提前退出、多代子进程和连续拉起服务。它检查子进程退出码和进入 Main 后写入的标记，覆盖精确匹配、相似参数、其他映像和正常渲染进程。成功时输出三轮 PASS 和每轮结束后的句柄数，退出码为 0。

## 实机对照

保持划词开关开启。每次切换启动方式前从托盘正常退出飞书，避免复用已有实例。

1. 直接运行 `%LOCALAPPDATA%\Feishu\Feishu.exe`，在能触发划词的应用中拖选普通文字，确认弹窗和 SelectionService 进程出现。
2. 按[启动说明](../README.md)通过启动器打开飞书，在同一应用拖选相同文字，核对拦截日志、服务进程和弹窗。
3. 再次拖选，检查服务按需重启时是否再次被拦截。停止操作后观察是否仍有密集重试。

若直接启动时也无法触发划词，仅凭没有弹窗无法确认拦截效果。
