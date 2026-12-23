# 飞书隔离实验记录

[方案对比与建议](isolation-options.md) · [当前启动器测试](README.md)

2026-12-23，Windows 11 专业工作站版 26H1，Build 28000.3784，x64。CPU 为 Ryzen 9 9950X，系统报告约 62 GiB 物理内存总量。环境中有 .NET SDK 11.0.101，原型目标为 .NET 10，使用 Microsoft.Mxc.Sdk 1.3.0、Electron 36.5.0 x64。系统已启用硬件虚拟化。

**代码状态**　原型已经回滚。以下内容记录当时的测试设计和结果，便于重建对照组。历史参数如 `--process`、`--check`、`--remove` 不属于当前启动器。不要将历史测试结果当作现有代码的回归测试报告。

## 测试对象与成功判据

| 对象 | 当时做了什么 | 可以证明什么 |
| --- | --- | --- |
| 原生 Win32 探针 | 创建已知宿主测试窗口，检查句柄和标题、默认桌面权限，识别带标记的合成鼠标移动 | 只证明指定 API 和该类事件的行为；未记录实际键入内容 |
| WinForms 记事本 | 自动选择并替换文字，调用按钮保存，宿主核对文件。第二轮另启子进程验证目录权限 | 控件、消息循环、子进程和读写路径；未验证实际鼠标点击或拼音候选框 |
| Electron 最小应用 | 加载本地 HTML，保留渲染沙盒、上下文隔离，禁用页面 Node 集成。渲染进程替换文字，主进程检查窗口可见且两个 PID 不同，再写出“你好，飞书” | 进程创建、渲染和结果回传；窗口可见标志不能证明宿主用户能直接操作 |
| 飞书客户端 | 区分安装入口 `%LOCALAPPDATA%\Feishu\Feishu.exe` 与实际映像 `app\Feishu.exe` | 必须有持续运行且响应的主窗口。入口退出码为 0 不能单独判定成功 |

只把 Electron 当作 Chromium 多进程兼容性样例。飞书与样例退出码相同，不能证明飞书采用相同的 Electron 版本或触发同一处断言。

## MXC ProcessContainer

### 窗口和鼠标对照

在同一交互会话的 Default 桌面，允许 GUI，关闭输入注入，请求禁止剪贴板。由宿主向当前光标位置发送带标记的合成鼠标移动。最初的零位移事件连普通进程都没有收到，那组数据作废。改用绝对坐标后，普通进程对照成功。

| 进程模式 | 自身窗口可见 | 识别已知宿主窗口 | 注册低级鼠标钩子 | 收到标记事件 |
| --- | --- | --- | --- | --- |
| 普通进程 | 是 | 是 | 成功 | 是 |
| ProcessContainer / Desktop | 是 | 是 | 成功 | 否 |
| ProcessContainer / Container | 是 | 否 | 成功 | 否 |

`Desktop` 枚举值表示使用现有桌面的句柄和原子表权限，并不新建桌面。`Container` 增加作业范围的窗口句柄和原子表限制。上述结果不能外推到真实全局键盘、Raw Input、辅助功能、截图或所有 Windows 版本。三个测试进程的 `OpenClipboard` 均成功，没有读取剪贴板内容，不能据此判断内容读写权限。参见 [MXC UI 策略](https://github.com/microsoft/mxc/blob/main/docs/backends/process-container/UIPolicy_Schema.md)。

### 启动与文件访问

| 对照 | 结果 | 解释 |
| --- | --- | --- |
| WinForms 单进程 | 通过 | 容器实际临时目录位于自己的包目录。改成显式传递测试文件位置后宿主能核对结果 |
| WinForms 子进程 | 通过 | 可读取授权目录中的文件。目录外测试文件的 `File.Exists` 为真，但实际读取失败 |
| Electron 普通启动 | 通过 | 有正确输出，退出码 0 |
| Electron 放入 ProcessContainer | `0x80000003` | 改用 Desktop 模式、禁用 GPU、显式允许桌面系统控制的各轮实验仍失败 |
| Electron 只运行 Node.js | 通过 | 未创建 Chromium 图形界面 |
| 禁网样例保留 MXC，关闭 Chromium 自带沙盒 | 通过 | 说明 Chromium 沙盒配置影响启动。此对照限本地样例，未用于飞书，不建议部署 |
| 飞书实际映像，独立配置路径 | `0x80000003` | 目录参数和环境变量没有阻止访问原来的 `%APPDATA%\LarkShell` |
| 授权读写 LarkShell 后复测 | `0x80000003` | 相关目录的拒绝记录消失，程序仍退出。改用 Handles 模式也未成功 |
| 飞书安装入口 | 入口返回 0 | 未留下可用飞书进程，判为失败 |

MXC 的 Block 诊断还出现过桌面、下载目录及 Chromium 注册表项的访问拒绝。没有证据能将其中某一条认定为崩溃原因。调试时不应因看到拒绝记录就扩大整盘或用户目录权限。另见 [Electron 进程沙盒说明](https://www.electronjs.org/docs/latest/tutorial/sandbox)。

## MXC IsolationSession

[最低版本表](https://github.com/microsoft/mxc/blob/main/docs/backends/process-container/os-version-support.md)中 26H1 的会话隔离门槛为 28000.3086。本机超过门槛，且 `MxcPlatform.GetAvailableBackends()` 列出了 IsolationSession。三次实际配置均失败。

| 位置 | 观测 |
| --- | --- |
| MXC | `IsoSessionOps.AddUserAsync2`，外层 `0x8007065F`，扩展错误 `0x80070005` |
| `%WINDIR%\Logs\IsolationSession.log` | 创建账户和登录步骤已完成，`CreateAgentAccount.LoadProfile` 中 `LoadUserProfile` 返回拒绝访问 |
| 用户配置文件服务 | 应用日志同一时段有 1500（加载失败）、1511（尝试临时配置）、1533（配置目录未能清理） |
| 设置页 | “系统 → AI 组件”没有相关开关。没有证据证明开关缺失是原因 |
| 测试残留 | 查询时未找到对应的三个本地账户，但三个配置目录仍在。没有接管或删除它们 |

已定位失败步骤，尚未确认底层原因。默认配置文件的大小、账户数量和系统功能开关都不足以单独定因。出现相同日志时先停止反复创建，避免产生更多残留。按失败时间关联两份日志，分享时隐去用户名、SID 和本地路径。

即使配置成功，仍需单独验证交互输入。原型计划通过标准流传递画面和窗口内输入，只完成了合成画面、输入序列、身份校验等离线测试。其他开发者报告过没有虚拟鼠标的情况，见 [MXC 可用性说明](https://github.com/microsoft/mxc/blob/main/docs/backends/isolation-session/availability.md)、[会话生命周期](https://github.com/microsoft/mxc/blob/main/docs/development/architecture/backends/isolation-session/state-aware-rust.md)和 [交互会话讨论](https://github.com/microsoft/mxc/issues/1705)。

## Win32 Desktop、作业对象和受限令牌

### 同一用户，不切换可见桌面

用 `CreateDesktop` 创建新桌面，通过 `STARTUPINFO.lpDesktop` 指定客户端启动位置。宿主窗口只包含预先设定的测试标题。

| 操作 | 默认桌面对照 | 新桌面，无额外 UI 限制 | 新桌面，叠加整组 UI 限制并保留剪贴板 |
| --- | --- | --- | --- |
| 直接读取宿主测试标题 | 成功 | 失败 | 失败 |
| 收到宿主带标记的鼠标事件 | 是 | 否 | 否 |
| 取得默认桌面的读取及钩子权限 | 成功 | 成功 | 成功 |
| 线程重新连接默认桌面 | 成功 | 成功 | 成功 |
| 连接后读取宿主测试标题 | 成功 | 成功 | 失败 |
| 剪贴板序列号 | 相同 | 相同 | 相同 |

这组实验没有修改宿主默认桌面的访问控制，也没有在两个桌面间实际复制粘贴。独立桌面能改变默认的事件分发范围，但同一身份可重新获得访问权。见[桌面访问权限](https://learn.microsoft.com/en-us/windows/win32/winstation/desktop-security-and-access-rights)。

### 分离 Job Object 各项 UI 限制

在新桌面上运行同一 Electron 样例，每组使用独立数据目录。所有组保留作业关闭时结束进程树的生命周期限制。

| 额外的 JOB_OBJECT_UILIMIT 项 | 退出码 | 得到正确文本 |
| --- | --- | --- |
| 无 | 0 | 是 |
| HANDLES、GLOBALATOMS、EXITWINDOWS、SYSTEMPARAMETERS、DISPLAYSETTINGS 分别单独启用 | 各为 1 | 否 |
| DESKTOP 单独启用 | `0x80000003` | 否 |
| 全部 UI 限制，排除剪贴板读写限制 | `0x80000003` | 否 |

单独施加 DESKTOP 足以在这套对照里复现异常，但 MXC 取消其桌面管理显式限制后仍异常，不能据此断定 MXC 只有这一个冲突点。

### 令牌和调试器组合

每组先用原生探针检查临时目录下的内外两个测试位置，再运行 Electron。外部文件放在获授权目录的上一级。仅给新建桌面、测试目录配置权限，低完整性组同时标记测试桌面和数据目录。结果只代表这些对象上的 ACL，不能推断整盘权限。

| 令牌组合 | 外部文件读 / 写 | 专用目录写入 | Electron 结果 |
| --- | --- | --- | --- |
| 移除可移除特权 | 可 / 可 | 可 | 通过 |
| 同上，附加调试器 | 可 / 可 | 可 | 通过，观察到 4 个进程 |
| 登录 SID 仅用于拒绝 | 原生探针初始化失败 `0xC0000142` | 未测 | `0x80000003` |
| WRITE_RESTRICTED | 可 / 否 | 可 | `0x00000086` |
| 限制读写的 SID 列表 | 否 / 否 | 可 | 等待 20 秒超时 |
| 加入登录 SID，限制写入并调试 | 可 / 否 | 可 | `0x80000003` |
| 加入登录 SID，限制读写并调试 | 否 / 否 | 可 | `0x80000003` |
| 低完整性 | 可 / 否 | 可 | `0x80000003` |

成功初始化的原生探针都能申请默认桌面的钩子权限。为新桌面单独授权、尝试继承窗口站和桌面句柄，也没有让禁用登录 SID 的方案正常工作。参见 [CreateRestrictedToken](https://learn.microsoft.com/en-us/windows/win32/api/securitybaseapi/nf-securitybaseapi-createrestrictedtoken)。

成功组保留了 Chromium 沙盒。样例核对 `app.getPath('userData')`，指定目录出现 `Local State` 和正确文本。相比之下，修改环境变量后 `SHGetKnownFolderPath` 仍未返回重定向的漫游目录。这一轮没有启动真实飞书。

## Windows Sandbox 与 Hyper-V

- **Windows Sandbox 渲染通过。** 用 `wsb start` 创建临时实例，关闭网络、麦克风和剪贴板，只读映射样例与测试脚本，仅允许写入专用结果目录。将样例复制到来宾后运行，收到“你好，飞书”。没有测试原账号或登录持久性。后台实例刚创建时，以 ExistingLogin 执行可能返回 `0x80070520`，需要先连接交互桌面并等待登录完成。参见[沙盒配置](https://learn.microsoft.com/en-us/windows/security/application-security/application-isolation/windows-sandbox/windows-sandbox-configure-using-wsb-file)。
- **单实例冲突可复现。** 确认没有既有实例后，用不同 ID 启动两次。第一次成功，第二次返回 `0x800401F6 (CO_E_APPSINGLEUSE)`，列表里仍只有第一个。测试只关闭了自己创建的实例。与[微软 FAQ](https://learn.microsoft.com/en-us/windows/security/application-security/application-isolation/windows-sandbox/windows-sandbox-faq)一致。
- **Hyper-V 仅查宿主。** `vmms` 和 `vmcompute` 正在运行，Hyper-V PowerShell 模块、VMConnect、MSTSC 存在。当前权限下 `Get-VM` 和 `Get-VMHost` 被拒绝，无法确认既有虚拟机及增强会话设置。没有新建来宾或测试真实飞书。

## 后续验收顺序

1. 先跑普通启动对照，再逐项增加限制。每轮记录 OS、SDK、客户端版本、启动路径、策略、退出码、子进程和结果文件。分配独立目录，防止复用旧结果。
2. 依次验证 WinForms 单进程、子进程、Electron 主进程与渲染进程。保留 Chromium 自身沙盒，确认输出来自本轮运行。
3. 在候选环境实测真实鼠标、中文输入法候选框、快捷键、缩放、菜单弹窗和多窗口。自动修改文本不能替代手工输入。
4. 彻底退出宿主飞书，验证来宾或隔离环境中的真实主窗口、账号登录、消息通知、更新、断开重连与重启后状态。先用可丢弃的测试账号和目录。
5. 宿主只拖选文字，不复制，确认无划词浮窗。再验证双向文本与图片复制、宿主文件不可意外读写、截屏范围和其他输入隔离。音视频、文件传输按需单独授权和复测。
