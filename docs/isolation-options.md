# 飞书客户端隔离方案评估

本文评估在 Windows 平台上隔离飞书客户端（Chromium / Electron 多进程架构）的各类技术路线，从隔离边界、Chromium 兼容性、日常使用体验和维护成本四个维度进行对比，为仓库架构演进提供选型参考。各方案的实测对照数据、错误码与验收方法见 [隔离机制验证记录](isolation-experiments.md)。

## 核心结论

1. **根本技术矛盾在于 Chromium 沙盒兼容性**：飞书采用多进程 Chromium 架构并依赖其内置沙盒。Windows 进程级、作业级和令牌级强限制机制（Job Object UI 限制、受限令牌、低完整性、MXC ProcessContainer）普遍与 Chromium 沙盒初始化冲突，难以在保留应用自身安全边界的前提下正常启动。
2. **仅需屏蔽跨应用划词，调试器拦截是最简路线**：通过 `DEBUG_PROCESS` 跟踪进程树并精准终止已知的 `SelectionService`，实现成本最低、体验完全原生，但只针对已知子进程行为，不构成安全隔离边界。
3. **需要完整强隔离与长期使用，Hyper-V 专用虚拟机是首选方向**：它是目前唯一能同时满足“阻断跨应用键鼠与窗口感知、独立文件系统与注册表、兼容 Chromium 沙盒、保留登录状态、按需共享剪贴板”的方案；核心权衡在于虚拟化资源开销与窗口集成体验。
4. **数据目录隔离属于正交问题**：如果诉求仅是让多份配置与缓存互不干扰，无需引入虚拟机，但单纯依赖环境变量或 `--user-data-dir` 无法彻底约束应用访问原有目录（例如 `%APPDATA%\LarkShell`），需要结合用户态虚拟文件系统或打包虚拟化方案评估。

## 隔离目标与设计约束

评估所有方案时，统一遵循以下目标与约束：

- **保留原生桌面体验**：运行 Windows 原生客户端，确保中文输入法（IME）、系统通知、高 DPI 缩放与登录态持久化可用。虽然 WPF + WebView2 封装网页版具备良好的浏览器隔离边界，但网页端体验无法满足要求，已排除。
- **阻断跨应用感知**：允许飞书在其自身窗口内正常响应选中与输入，但不应感知宿主其他应用的划词、键鼠输入、窗口内容或屏幕画面。宿主桌面不弹出划词浮窗只能说明该表象消失，不能单独证明全局监听已被阻断。
- **剪贴板作为可控共享通道**：允许用户主动复制粘贴文本或图片跨界交互。验证隔离效果时，需将“仅划词不复制”与“显式复制粘贴”分开测试。
- **区分文件隔离的三个层次**：评估文件与配置隔离时，需分别确认应用**默认写入何处**、**能否读取宿主原有文件**以及**能否修改宿主原有文件**，这三者并不等价。
- **失败即中止（Fail-Closed）**：隔离环境初始化失败时应直接中止启动，不得静默回退到宿主桌面无隔离启动。

## 方案能力与可行性对比

图例：`✅` 满足要求 / 可行 · `⚠️` 部分满足或存在前提限制 · `❌` 不满足 / 存在阻塞冲突 · `🔍` 架构可行但待实机验证

| 隔离层级 | 方案 | 全局输入与划词 | 窗口与截屏 | 文件与注册表 | 剪贴板控制 | Chromium 沙盒兼容 | 体验、IME 与登录持久 | 综合评估 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 进程行为拦截 | **调试器进程拦截**（`DEBUG_PROCESS`） | ⚠️ 仅精准终止已知 `SelectionService`，其余监听不设防 | ❌ 仍在宿主桌面 | ❌ 沿用当前用户权限 | ✅ 原生共享 | ✅ 完全兼容 | ✅ 原生体验，沿用原登录态 | **轻量实用基线**，改动最小，但不构成安全边界 |
| 桌面与对象隔离 | **独立 Win32 Desktop**（可叠加调试器） | ⚠️ 默认钩子分离，但同用户可重新连接宿主默认桌面 | ⚠️ 默认不可见，但同用户可重连 | ❌ 同用户、同路径 | ✅ 同窗口站原生共享 | ✅ Electron 实测通过（仅移除多余特权） | ⚠️ 需切换桌面或自研窗口代理；IME 与弹窗待验证 | **弱隔离备选**，缺少文件与身份边界，交互改造成本高 |
| 桌面与对象隔离 | **独立 Window Station** | ⚠️ 取决于对象权限与用户令牌 | ⚠️ 独立窗口站，边界强于独立桌面 | ❌ 取决于用户令牌 | ⚠️ 原生分离，需额外桥接 | 🔍 未验证 | ❌ 非交互窗口站无法直接切换显示 | **不推荐**，交互与显示链路工程复杂度过高 |
| 进程级限制 | **Job Object UI 限制** | ⚠️ 可限制句柄与桌面操作，非完整输入隔离 | ⚠️ 可限制跨窗口句柄访问 | ❌ 不提供文件隔离 | ✅ 可按标志保留共享 | ❌ 单项 UI 限制即导致 Electron 异常退出 | ❌ 无法正常运行 Chromium GUI | **不可用于隔离**，仅适合保留生命周期限制用于清理进程树 |
| 进程级限制 | **受限令牌 / 低完整性** | ❌ 已初始化进程仍可申请默认桌面钩子权限 | ❌ 无法阻断默认桌面访问 | ⚠️ 可限制部分读写，但不自动重定向路径 | ✅ 取决于权限配置 | ❌ 禁用登录 SID、写受限、低完整性均与 Electron 冲突 | ❌ 无法正常启动 Chromium GUI | **不可行**，强限制与 Chromium 初始化直接冲突 |
| 系统容器 / 会话 | **MXC ProcessContainer** | ⚠️ 仅阻断部分合成事件；MXC 尚未实现全局钩子（`WH_*_LL`）与 Raw Input 限制 | ⚠️ `Container` 模式限制宿主窗口句柄 | ⚠️ 可按路径策略阻断读取，无透明重定向 | ⚠️ 可配置策略 | ❌ Electron 与飞书均触发断点异常（`0x80000003`） | ❌ 仅 WinForms 正常，Chromium 无法启动 | **不可行**，与 Chromium 沙盒存在底层冲突 |
| 系统容器 / 会话 | **MXC IsolationSession** | ✅ 独立用户、会话、窗口站与桌面 | ✅ 独立桌面边界（进程枚举部分隔离，共享内核与 WMI） | ⚠️ 依赖隔离账户 ACL（无 MXC 文件/网络过滤；需部署或授权飞书程序目录） | ⚠️ 默认分离，需桥接 | 🔍 账户配置阶段阻塞，未进入 GUI | ⚠️ 需自研截屏与输入转发，虚拟鼠标等交互不成熟 | **暂不可行**，依赖系统隔离账户配置且交互链路未成熟 |
| 轻量虚拟化 | **Windows Sandbox** | ✅ 独立虚拟环境，仅接收转发输入 | ✅ 独立来宾画面 | ✅ 独立临时系统，可显式映射目录 | ✅ 可按配置开关 | ✅ Electron 保留默认沙盒通过 | ❌ 系统级单实例限制；销毁后丢失登录与状态 | **适合一次性验证**，无法承载常驻客户端长期运行 |
| 完整虚拟化 | **Hyper-V 专用虚拟机** | ✅ 独立来宾系统，隔离所有全局钩子 | ✅ 独立来宾画面 | ✅ 独立持久虚拟磁盘，可关闭驱动器共享 | ✅ 增强会话可配置重定向 | ✅ 完整 Windows 系统，架构天然兼容（待实机验证飞书） | ⚠️ 持久磁盘保留登录；资源开销最高，需解决窗口集成与 IME 验收 | **长期强隔离首选**，边界最完整，重点验证日常交互与窗口集成 |

### 关键技术取舍说明

- **为什么 Win32 Desktop 不是安全边界**：[Win32 Desktop](https://learn.microsoft.com/en-us/windows/win32/winstation/desktops) 与任务视图中的虚拟桌面不同，它负责隔离窗口消息与钩子，而 [Window Station](https://learn.microsoft.com/en-us/windows/win32/winstation/window-stations) 拥有剪贴板。在未改变用户身份和对象权限的前提下，独立桌面上的线程仍可调用 [SetThreadDesktop](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setthreaddesktop) 在不触发 [SwitchDesktop](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-switchdesktop) 切屏的情况下重新连接默认桌面，从而重新获取宿主窗口访问权。
- **为什么进程级沙盒普遍与飞书冲突**：Chromium 自身依赖嵌套沙盒、受限令牌、作业对象及桌面对象来隔离渲染与 GPU 进程。在外部再叠加 Job Object UI 限制、受限令牌、低完整性或 MXC ProcessContainer 时，极易破坏 Chromium 的内部沙盒假设，导致进程在初始化阶段触发断点异常（`0x80000003`）或 DLL 初始化失败（`0xC0000142`）。关闭 Chromium 自身沙盒虽可在本地样例中绕过部分冲突，但会削弱浏览器引擎本身的安全防线，不应作为正式方案。
- **为什么 Windows Sandbox 不适合长期使用**：Windows Sandbox 在系统层面强制单实例（并发启动会触发 `CO_E_APPSINGLEUSE`），且每次销毁实例都会重置系统状态。仅保留映射目录中的文件也无法保证依赖系统凭据或机器密钥的登录态可跨实例复用。

## 正交选型：文件系统与数据目录隔离

如果目标仅是将飞书的配置、缓存与下载目录与宿主原有数据隔开，可以独立于窗口/输入隔离进行选型：

| 手段 | 作用机制 | 可解决的问题 | 局限与风险 |
| --- | --- | --- | --- |
| **环境变量重定向**（`TEMP` / `APPDATA` / `LOCALAPPDATA`） | 启动前修改子进程环境变量 | 引导遵守环境变量的组件写入指定位置 | 通过 `SHGetKnownFolderPath` 等 Windows Known Folder API 查询时仍返回原路径 |
| **Chromium `--user-data-dir`** | 传递 Chromium 标准启动参数 | 重定向 Chromium 核心用户数据目录（如 `Local State`） | 应用私有组件可能忽略该参数；飞书实测仍会访问 `%APPDATA%\LarkShell` |
| **ACL / 受限令牌** | 通过对象访问控制列表拒绝读写 | 阻止进程读取或篡改指定宿主目录 | 拒绝访问不会自动重定向到新路径，应用可能直接报错或崩溃 |
| **[USVFS](https://github.com/ModOrganizer2/usvfs)**（用户态 API Hook） | 拦截文件 API，构建虚拟目录视图并指定写入目标 | 无需虚拟机即可为目标进程透明重定向路径 | 合并视图可能暴露原目录；不能假定既有文件自动写时复制，也不构成安全边界；需与 Chromium 及调试器联测 |
| **[MSIX 虚拟化](https://learn.microsoft.com/windows/msix/msix-containerization-overview)** | 由系统按包虚拟化受支持路径下的文件与注册表写入 | 提供系统级原生路径隔离与干净卸载 | 不保证覆盖任意自定义路径；需评估重新打包、签名、应用自更新及兼容性成本 |
| **独立虚拟磁盘（Hyper-V）** | 来宾系统拥有完全独立的磁盘与用户配置文件 | 原生路径无需改写即可彻底隔离读写与可见性 | 仅当主动开放共享驱动器、剪贴板或网络通道时才存在跨界数据流出 |

> **USVFS 评估要点**：参考 Mod Organizer 2 的[映射构建](https://github.com/ModOrganizer2/modorganizer/blob/master/src/organizercore.cpp)、[连接层](https://github.com/ModOrganizer2/modorganizer/blob/master/src/usvfsconnector.cpp)与 [USVFS 接口](https://github.com/ModOrganizer2/usvfs/blob/master/include/usvfs/usvfs.h)（`LINKFLAG_CREATETARGET` 控制新建、移动与复制目标），其设计初衷是“合并覆盖视图”。若用于飞书多实例或目录隔离，需重点验证如何让原账号目录完全不可见，并覆盖同名文件、目录枚举、覆盖、改名、删除、子进程继承与重启后一致性。

## Hyper-V 方案的窗口集成路线

在确定采用 Hyper-V 专用虚拟机作为强隔离方向时，建议先验证基础虚拟机的日常工作流，再决定窗口集成的投入深度。

### 显示与窗口集成对比

| 集成方式 | 客户端体验 | 工程成本与风险 |
| --- | --- | --- |
| **[VMConnect 增强会话](https://learn.microsoft.com/en-us/windows-server/virtualization/hyper-v/enhanced-session-mode)** | 在单个窗口内操作来宾桌面，原生支持动态分辨率、剪贴板、音频与设备重定向 | 成本最低，无需自研渲染或输入协议；需配置宿主增强会话与来宾远程桌面，关闭驱动器共享 |
| **WPF 嵌入式 RDP 客户端** | 由启动器接管生命周期、窗口图标与任务栏入口，来宾内飞书最大化运行以弱化桌面存在感 | 中等；本质仍为单张远程桌面，需处理凭据认证、高 DPI 缩放、焦点切换、断线重连、多显示器与弹窗体验 |
| **[RemoteApp](https://learn.microsoft.com/en-us/windows-server/remote/remote-desktop-services/remote-desktop-services-overview)** | 飞书窗口以独立无缝窗口形态融入宿主桌面，体验最接近本地原生应用 | 风险最高；官方正式支持的发布端主要面向 Windows Server RDS 与 Azure Virtual Desktop，普通 Windows 11 来宾的受支持程度与授权需先核实 |

### 推荐起步配置与验证策略

- **虚拟机基准规格**：第二代（Generation 2）虚拟机、4 vCPU、4 GB 启动内存（8 GB 动态上限）、80 GB 动态扩展 VHDX、启用安全启动与虚拟 TPM（满足 [Windows 11 虚拟机要求](https://learn.microsoft.com/en-us/windows/whats-new/windows-11-requirements)），来宾系统需具备合法授权。
- **最小通道开放原则**：首轮仅启用 NAT 网络与剪贴板重定向，禁用宿主驱动器共享，音视频设备按需开放。依据来宾系统版本配置[远程桌面剪贴板策略](https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-remotedesktopservices)，优先仅允许双向文本与图片复制，避免默认开放文件传输。
- **先工作流、后无缝化**：先通过 VMConnect 增强会话完成真实飞书的登录持久化、中文输入法、消息通知、休眠/保存状态恢复与完整重启验证；确认基础体验达标后，再投入嵌入式 RDP 或 RemoteApp 开发。
