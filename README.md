# 飞书启动器

一个用来屏蔽 Windows 版飞书全局划词的小工具。它通过 Windows 调试 API 启动并跟踪飞书，在后台的划词服务（`SelectionService`）拉起时直接将其终止，不影响飞书其他正常使用。

![飞书全局划词弹窗](docs/images/selection-popup.png)

适用于 Windows 10 及以上（x64），单文件绿色版，直接运行 `FeishuLauncher.exe` 即可。

## 使用方式

1. 先从系统托盘彻底退出飞书（如果检测到已有 `Feishu` 进程，启动器会直接退出，返回码 `2`）。
2. 运行 `FeishuLauncher.exe`，它会自动拉起 `%LOCALAPPDATA%\Feishu\Feishu.exe`。
3. 保持弹出的命令行窗口不要关闭。关闭窗口不会顺带关掉飞书，但之后就不会再拦截了。

## 工作原理

启动器以 `DEBUG_PROCESS` 方式拉起飞书入口程序，并监听后代进程的创建事件。只要发现 `app\Feishu.exe` 启动时同时带有下面两个参数，就在进程创建事件里直接终止它：

- `--type=utility`
- `--utility-sub-type=text_picker.selection.mojom.SelectionService`

注意事项：

- 飞书之后再次按需拉起划词服务时仍会被拦截；如果读取进程路径或命令行失败，启动器会放行并打印错误。
- 仅对启动器拉起的进程树生效。手动另启、脱离调试链，或后续飞书更新改了参数名的情况不受影响。
- 挂载调试器可能会对程序时序有轻微影响；这个工具只拦这一项服务，不是完整的进程隔离方案。

## 从源码构建

需要 Windows x64 环境、.NET 10 SDK、Visual Studio 的“使用 C++ 的桌面开发”工作负载以及 Windows SDK。在仓库根目录运行：

```powershell
dotnet publish src/FeishuLauncher -c Release -r win-x64
.\artifacts\publish\FeishuLauncher\release_win-x64\FeishuLauncher.exe
```

测试方法见 [测试说明](docs/README.md)。

## 许可协议

本项目采用 [MIT + NO CLAUDE License (MITNC-1.0)](LICENSE)（`LicenseRef-MITNC-1.0`）协议。
