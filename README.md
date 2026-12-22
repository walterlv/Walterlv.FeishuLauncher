# 飞书启动器

适用于 Windows x64 和 .NET 10。先从托盘正常退出飞书，在项目根目录运行以下命令并保持启动器窗口打开。

```powershell
dotnet build -c Release
.\Launcher\bin\Release\net10.0\FeishuLauncher.exe
```

发现已有 Feishu 进程时直接返回 2，未接管。启动器从 %LOCALAPPDATA%\Feishu\Feishu.exe 启动，使用 DEBUG_PROCESS 跟踪后代。仅当运行映像为同目录下的 app\Feishu.exe 且同时存在以下两个完整参数时，在创建调试事件中终止该进程。

- `--type=utility`
- `--utility-sub-type=text_picker.selection.mojom.SelectionService`

此时进程对象已经创建，父进程能观察到退出，也可以再次启动服务。启动器立即处理每次匹配。无法读取路径或参数时放行并报告错误。关闭启动器后停止监控。独立启动、脱离调试链或参数变化的进程不受此规则保护。调试可能影响程序时序和异常处理，拦截单项服务无法提供完整隔离。

## 可控测试

构建后运行 `.\Tests\bin\Release\net10.0\Tests.exe`。测试在临时目录模拟入口提前退出和多代子进程，检查退出码及 Main 写入的标记，并报告每轮结束后的句柄数。无需退出日常使用的飞书。
