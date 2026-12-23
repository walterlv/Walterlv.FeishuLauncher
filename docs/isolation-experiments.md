# 隔离机制验证记录

本文记录 [飞书客户端隔离方案评估](isolation-options.md) 背后的对照实验设计、关键观测数据与错误码，用于说明各隔离机制的实际能力边界及与 Chromium 沙盒的兼容性表现，并提供可复现的验收方法。启动器自身的自动化与实机测试见 [测试说明](README.md)。

## 参考验证环境

以下实验结论受操作系统版本、SDK 能力及 Chromium 沙盒实现影响，参考基准环境如下：

- **操作系统**：Windows 11 专业工作站版 26H1（Build 28000.3784，x64），已启用硬件虚拟化
- **运行时与框架**：.NET 10 目标框架、Microsoft.Mxc.Sdk 1.3.0
- **Chromium 兼容基线**：Electron 36.5.0（x64）

## 测试对象与判定标准

为避免误判实验结论，不同测试对象仅用于证明其对应的能力维度：

| 测试对象 | 测试行为 | 可证明的维度 | 不可外推的边界 |
| --- | --- | --- | --- |
| **原生 Win32 探针** | 检测已知宿主窗口句柄与标题、探测默认桌面访问/钩子权限、接收带标记的合成鼠标移动事件 | 指定 Win32 API、对象权限与该类合成事件的行为 | 未覆盖真实全局键盘、Raw Input、UI Automation 或截图 API |
| **WinForms 最小应用** | 自动替换文本并写入指定文件；拉起子进程读写授权目录与外部目录 | 传统 Win32/GUI 消息循环、子进程继承与文件 ACL 行为 | 不能替代真实鼠标操作或中文输入法（IME）候选框验证 |
| **Electron 最小应用** | 加载本地 HTML，保持渲染沙盒与上下文隔离开启、禁用页面 Node 集成；主进程校验窗口可见且渲染进程 PID 独立后写出结果文件 | Chromium 多进程沙盒初始化、渲染管线与基本 IPC | 窗口可见标志不代表宿主用户可流畅交互；与飞书出现相同退出码不能直接断定为同一处断言 |
| **真实飞书客户端** | 区分安装入口 `%LOCALAPPDATA%\Feishu\Feishu.exe` 与实际主程序 `app\Feishu.exe` | 完整客户端兼容性 | 必须存在持续运行且可响应的主窗口；安装入口退出码为 `0` 不能单独判定启动成功 |

## Job Object UI 限制

**结论**：在独立 Win32 Desktop 上运行 Electron 样例时，**启用任何一项 `JOB_OBJECT_UILIMIT_*` 限制都会破坏 Electron 启动**，仅保留 `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`（用于关闭时清理进程树）可正常通过。

每组实验使用独立数据目录，并保留作业关闭时终止进程树的生命周期限制：

| 额外启用的 `JOB_OBJECT_UILIMIT` 项 | 退出码 | 结果文件是否生成 |
| --- | --- | --- |
| 无 | `0` | 是 |
| `HANDLES`、`GLOBALATOMS`、`EXITWINDOWS`、`SYSTEMPARAMETERS`、`DISPLAYSETTINGS` 分别单独启用 | 各为 `1` | 否 |
| `DESKTOP` 单独启用 | `0x80000003` | 否 |
| 全部 UI 限制（仅排除剪贴板读写限制） | `0x80000003` | 否 |

单独启用 `DESKTOP` 限制即可复现 `0x80000003`（`STATUS_BREAKPOINT`），但结合下方 MXC 实验可知，取消显式桌面管理限制后仍可能触发相同异常，说明 Chromium 与外部容器/作业限制之间存在不止一处冲突点。

## 受限令牌与低完整性级别

**结论**：除“仅移除可移除特权（可叠加调试器）”外，其余通过 [CreateRestrictedToken](https://learn.microsoft.com/en-us/windows/win32/api/securitybaseapi/nf-securitybaseapi-createrestrictedtoken) 或低完整性级别施加的文件/权限强限制均与 Electron 冲突；且所有能正常初始化的原生探针仍可申请默认桌面的钩子权限。

每组先运行原生 Win32 探针检测专用目录（已授权）与上一级外部文件的读写权限，再运行保留默认沙盒的 Electron 样例（低完整性组同时为测试桌面和数据目录设置低完整性标签）：

| 令牌配置 | 外部文件读 / 写 | 专用目录写入 | Electron 结果 |
| --- | --- | --- | --- |
| 移除可移除特权 | 可 / 可 | 可 | 通过 |
| 移除可移除特权 + 附加调试器 | 可 / 可 | 可 | 通过（观察到 4 个进程） |
| 禁用登录 SID（仅用于拒绝） | 探针初始化失败（`0xC0000142`） | 未测 | `0x80000003` |
| `WRITE_RESTRICTED` | 可 / 否 | 可 | `0x00000086` |
| 限制读写的 SID 列表 | 否 / 否 | 可 | 等待 20 秒超时 |
| 保留登录 SID + 限制写入 + 调试器 | 可 / 否 | 可 | `0x80000003` |
| 保留登录 SID + 限制读写 + 调试器 | 否 / 否 | 可 | `0x80000003` |
| 低完整性级别 | 可 / 否 | 可 | `0x80000003` |

关键补充观测：

- **句柄继承无法绕过登录 SID 限制**：为新建桌面单独授权并尝试继承窗口站与桌面句柄，仍无法让禁用登录 SID 的进程正常初始化（`0xC0000142`）。
- **受限 SID 列表的读隔离依赖目录 ACL**：`限制读写的 SID 列表` 中包含 `BUILTIN\Users` 时，仅在 `BUILTIN\Users` 无读权限的路径（如 `%TEMP%`）下能阻断外部读取；在 `BUILTIN\Users` 拥有默认读权限的卷上外部读取仍会成功。
- **路径重定向对比**：通过组中 Electron 校验 `app.getPath('userData')` 并在指定目录生成了 `Local State` 与输出文件；而仅修改 `APPDATA` 等环境变量时，`SHGetKnownFolderPath` 仍返回系统原始漫游目录。

## 独立 Win32 Desktop

**结论**：通过 `CreateDesktop` 与 `STARTUPINFO.lpDesktop` 将进程放入独立桌面后，默认状态下无法直接读取宿主窗口标题或接收宿主桌面的标记鼠标事件，但**同一用户身份的进程仍可主动获取默认桌面权限并调用 `SetThreadDesktop` 重连回去**。

实验在不修改宿主默认桌面 ACL、不切换可见桌面的前提下进行（见 [桌面安全与访问权限](https://learn.microsoft.com/en-us/windows/win32/winstation/desktop-security-and-access-rights)）：

| 探测操作 | 默认桌面（对照） | 独立桌面（无额外 UI 限制） | 独立桌面 + 全套 UI 限制（保留剪贴板） |
| --- | --- | --- | --- |
| 直接读取宿主测试窗口标题 | 成功 | 失败 | 失败 |
| 接收宿主带标记的鼠标事件 | 是 | 否 | 否 |
| 获取默认桌面的读取与钩子权限 | 成功 | 成功 | 成功 |
| 线程重新连接默认桌面（`SetThreadDesktop`） | 成功 | 成功 | 成功 |
| 重连后读取宿主测试窗口标题 | 成功 | 成功 | 失败 |
| 剪贴板序列号是否与宿主一致 | 相同 | 相同 | 相同 |

## MXC ProcessContainer

### 窗口与低级鼠标钩子对照

**结论**：`Container` 隔离级别可阻止进程识别已知宿主窗口并阻断标记鼠标事件，但 `Desktop` 级别仍可识别宿主窗口，且两者均能成功注册低级鼠标钩子。

实验在同一交互会话的默认桌面上允许 GUI、关闭输入注入、请求禁止剪贴板，由宿主通过 `SendInput` 向当前光标位置发送带标记的绝对虚拟桌面坐标合成鼠标移动事件（注意：相对零位移的 `mouse_event` 连普通对照进程都无法收到，需改用绝对虚拟桌面坐标；策略说明见 [MXC UI Policy Schema](https://github.com/microsoft/mxc/blob/main/docs/backends/process-container/UIPolicy_Schema.md)，其中对全局 Hooks、Raw Input 与 Foreground 的限制目前仍列为待实现项）：

| 进程模式 | 自身窗口可见 | 识别已知宿主窗口 | 注册低级鼠标钩子 | 收到标记鼠标事件 |
| --- | --- | --- | --- | --- |
| 普通进程（对照） | 是 | 是 | 成功 | 是 |
| ProcessContainer / `Desktop` | 是 | 是 | 成功 | 否 |
| ProcessContainer / `Container` | 是 | 否 | 成功 | 否 |

> `Desktop` 枚举值表示复用现有桌面的句柄与原子表权限，并不会创建新桌面；`Container` 则叠加作业范围的窗口句柄与原子表限制。三组进程调用 `OpenClipboard` 均返回成功，因未执行内容读取，不能仅凭此判断剪贴板内容访问是否被阻断。

### 应用启动与文件访问对照

**结论**：传统 WinForms 进程与子进程可在 MXC ProcessContainer 中按预期运行并受文件策略约束，但 **Electron 与飞书在保留 Chromium 沙盒的情况下均触发 `0x80000003` 崩溃**。

| 测试场景 | 结果 | 现象与分析 |
| --- | --- | --- |
| WinForms 单进程 | 通过 | 容器会使用自身的包临时目录；显式传递文件路径后宿主可正常核对输出 |
| WinForms 子进程文件访问 | 通过 | 可读取授权目录文件；目录外文件 `File.Exists` 为真，但实际读取被拒绝 |
| Electron 普通启动（对照） | 通过 | 输出正确，退出码 `0` |
| Electron 放入 ProcessContainer | `0x80000003` | 仅运行 `electron.exe --version` 即在沙盒早期初始化阶段崩溃；切换 `Desktop` 模式、禁用 GPU 或显式放开桌面系统控制后均仍失败 |
| Electron 仅运行 Node.js（无 GUI） | 通过 | 未初始化 Chromium 图形与渲染沙盒 |
| Electron 禁网样例 + 关闭 Chromium 沙盒 | 通过 | 证实冲突与 [Chromium 进程沙盒](https://www.electronjs.org/docs/latest/tutorial/sandbox)相关；仅用于定位原因，不应部署 |
| 飞书 `app\Feishu.exe` + 独立配置路径 | `0x80000003` | 参数与环境变量未阻止其尝试访问原有 `%APPDATA%\LarkShell` |
| 飞书授权读写 `LarkShell` 后复测 | `0x80000003` | 对应目录的拒绝日志消失，但仍崩溃；切换 `Handles` 模式同样失败 |
| 飞书安装入口 `%LOCALAPPDATA%\Feishu\Feishu.exe` | 入口返回 `0` | 未留下可用飞书主进程，判为失败 |

> MXC 的 Block 诊断日志同时记录过对 `dbghelp.dll`、桌面、下载目录及 Chromium 注册表项的访问拒绝，但尚无证据表明其中某一条是崩溃的直接根因（社区同类反馈如 `openai/codex#57505` 指出 Windows MXC 下 Chromium 沙盒初始化调用 `CreateWindowStationW` 会被拒绝）。排查此类问题时，不应因看到拒绝日志而盲目放开整盘或用户目录权限。另需注意，MXC `ProcessContainer` 要求自定义环境变量必须包含 `SYSTEMROOT` 与 `LOCALAPPDATA`，且容器内 `Path.GetTempPath()` 会优先使用容器自身的包临时目录而非启动器传入的 `TEMP`/`TMP`。

## MXC IsolationSession

**结论**：即使操作系统版本高于[最低版本要求](https://github.com/microsoft/mxc/blob/main/docs/backends/process-container/os-version-support.md)（26H1 需 Build 28000.3086 及以上）且 `MxcPlatform.GetAvailableBackends()` 报告该后端可用，实际创建隔离账户并加载用户配置时仍可能因系统权限或配置服务失败而阻塞。

| 观测来源 | 典型现象 |
| --- | --- |
| MXC 调用链 | `IsoSessionOps.AddUserAsync2` 返回外层错误 `0x8007065F`，扩展错误 `0x80070005`（拒绝访问） |
| `%WINDIR%\Logs\IsolationSession.log` | 账户创建与登录完成，但在 `CreateAgentAccount.LoadProfile` 调用 `LoadUserProfile` 时返回拒绝访问 |
| Windows 事件日志（User Profile Service） | 同一时段出现事件 1500（配置加载失败）、1511（尝试临时配置）、1533（配置目录清理失败） |

排查与风险提示：

- 满足 OS 版本门槛且 `GetAvailableBackends()` 列出 `IsolationSession` 并不能保证设备已启用该能力（且 MXC 无法自行开启；同时 `WindowsSandbox`、`Hyperlight` 虽可能出现在可用列表中，但在 V1 SDK 中仍属实验性后端、无法直接创建）。此外，在非交互会话中调用会失败（如计划任务中 `ActivateInstance` 返回 `0x80070005`，Session 0 中 `StartSessionAsync` 返回 `0x80040233`）。
- 遇到 `LoadUserProfile` 失败时应停止反复重试创建，避免在系统中残留无法通过 MXC 接口清理的隔离用户配置目录；需按时间戳关联 `IsolationSession.log` 与 User Profile Service 事件日志进行诊断。
- 即使会话创建成功，飞书默认按用户安装在 `%LOCALAPPDATA%\Feishu\app` 下，跨隔离账户启动还需处理程序目录部署或 ACL 授权，且交互体验仍需单独验证（社区已有缺少虚拟鼠标支持等反馈）。相关架构与已知问题见 [MXC 可用性说明](https://github.com/microsoft/mxc/blob/main/docs/backends/isolation-session/availability.md)、[会话生命周期架构](https://github.com/microsoft/mxc/blob/main/docs/development/architecture/backends/isolation-session/state-aware-rust.md) 与 [交互会话讨论](https://github.com/microsoft/mxc/issues/1705)。

## Windows Sandbox 与 Hyper-V

- **Windows Sandbox 可运行默认沙盒下的 Electron**：通过 `wsb start` 启动临时实例（关闭网络、麦克风与剪贴板，只读映射样例，仅可写映射结果目录），将样例复制至来宾内执行后正常输出预期结果。需注意 `wsb start` 本身不会建立交互登录会话，直接以 `ExistingLogin` 执行会返回 `0x80070520`，必须先执行 `wsb connect --id <id>` 建立交互会话后再执行命令（配置参考 [Windows Sandbox 配置说明](https://learn.microsoft.com/en-us/windows/security/application-security/application-isolation/windows-sandbox/windows-sandbox-configure-using-wsb-file)）。
- **Windows Sandbox 单实例限制**：并发启动第二个不同 ID 的实例时，系统返回 `0x800401F6`（`CO_E_APPSINGLEUSE`），与 [Windows Sandbox FAQ](https://learn.microsoft.com/en-us/windows/security/application-security/application-isolation/windows-sandbox/windows-sandbox-faq) 所述限制一致。
- **Hyper-V 宿主依赖**：需要 `vmms`、`vmcompute` 服务运行，以及 Hyper-V PowerShell 管理模块、`vmconnect.exe` 与 `mstsc.exe` 就绪。执行 `Get-VM` / `Get-VMHost` 及创建来宾需要管理员或 Hyper-V Administrators 权限；真实飞书在来宾内的完整体验尚待按下方流程验收。

## 后续方案验收清单

验证任何新隔离方案（尤其是 Hyper-V 虚拟机与窗口集成方案）时，建议按以下顺序递进验收，避免跳过前置假设：

1. **建立基线对照**：先执行普通无限制启动，再逐项叠加隔离策略。每轮记录 OS 版本、客户端版本、启动路径、策略配置、退出码、子进程树与输出文件，并使用独立数据目录防止结果污染。
2. **验证基础兼容性**：依次验证 WinForms 单进程、子进程、以及**保留默认 Chromium 沙盒**的 Electron 主进程与渲染进程，确认输出确实来自本轮执行。
3. **验证手工交互体验**：实测真实鼠标点击、中文输入法候选框位置与上屏、常用快捷键、高 DPI 缩放、右键菜单弹窗与多窗口切换，不以自动化脚本替换文本代替手工输入验证。
4. **验证真实飞书全生命周期**：先彻底退出宿主飞书，在隔离环境中验证主窗口响应、账号登录、消息通知、应用自更新，以及断开重连、保存/恢复状态和完整关机重启后的登录持久性（初期使用可丢弃测试账号与目录）。
5. **验证隔离边界与可控共享**：在宿主其他应用中**仅拖选文字不复制**，确认无划词浮窗且飞书无感知；再分别验证文本与图片的双向剪贴板复制、宿主文件不可意外读写、截屏范围隔离；音视频与文件传输按需单独授权并复测。
