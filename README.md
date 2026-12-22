# 飞书启动器

适用于 Windows 10 及以上 x64 系统。发布版是 Native AOT 单文件程序，只需复制 `FeishuLauncher.exe`，无需另装 .NET 运行时。请先从托盘正常退出飞书，再运行启动器并保持窗口打开。

## 从源码发布

构建机需要 .NET 10 或更高版本的 SDK、Visual Studio 的“使用 C++ 的桌面开发”工作负载和 Windows SDK。在仓库根目录执行以下命令。

```powershell
dotnet publish src/FeishuLauncher -c Release -r win-x64
.\artifacts\publish\FeishuLauncher\release_win-x64\FeishuLauncher.exe
```

## 工作方式

发现已有 `Feishu` 进程时直接返回 2，未接管。启动器从 `%LOCALAPPDATA%\Feishu\Feishu.exe` 启动，使用 `DEBUG_PROCESS` 跟踪后代。仅当运行映像为同目录下的 `app\Feishu.exe` 且同时存在以下两个完整参数时，在创建调试事件中终止该进程。

- `--type=utility`
- `--utility-sub-type=text_picker.selection.mojom.SelectionService`

此时进程对象已经创建，父进程能观察到退出，也可以再次启动服务。启动器立即处理每次匹配。无法读取路径或参数时放行并报告错误。关闭启动器后停止拦截。独立启动、脱离调试链或参数变化的进程不受此规则保护。调试可能影响程序时序和异常处理，拦截单项服务无法提供完整隔离。

## 仓库结构

- [src/FeishuLauncher](src/FeishuLauncher) 包含启动器，CsWin32 根据 [NativeMethods.txt](src/FeishuLauncher/NativeMethods.txt) 在编译时生成 Windows API 绑定。
- [tests/FeishuLauncher.Tests](tests/FeishuLauncher.Tests) 包含独立运行的进程树测试程序。
- [build](build) 管理版本号，[Directory.Build.props](Directory.Build.props) 统一项目设置。
- [docs](docs/README.md) 说明如何运行可控测试和实机对照测试。
- `artifacts/` 存放本地构建产物，不提交到 Git。

## 许可协议

本项目采用 [MIT + NO CLAUDE License (MITNC-1.0)](LICENSE)（`LicenseRef-MITNC-1.0`）协议。
