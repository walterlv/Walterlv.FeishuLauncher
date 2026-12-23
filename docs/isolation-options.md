# Windows 版飞书的隔离方案对比

研究截至 2026-12-23。原型代码已回滚，当前[启动器](../src/FeishuLauncher/Program.cs)仅通过调试 API 跟踪进程树并终止划词服务。本文中的其他模式、探针和示例均为研究记录。当前可执行的测试见[测试说明](README.md)。

## 如何选

| 希望达成的目标 | 优先选择 | 关键取舍 |
| --- | --- | --- |
| 日常使用原生飞书，只去掉跨应用划词浮窗 | 保留现有调试器 | 改动最小。依赖飞书的进程结构和参数，无法限制其他监听方式 |
| 在不启动虚拟机的情况下减少跨桌面干扰 | 继续试验独立 Win32 Desktop，可叠加调试器 | Electron 样例能运行。普通钩子分属不同桌面，但同一用户的进程能重新连接宿主桌面。交互仍是难点 |
| 长期隔离原生飞书，保留登录和剪贴板 | **优先验证独立 Hyper-V 虚拟机 + VMConnect 增强会话** | 独立系统和持久盘，代价是额外资源、系统维护和窗口集成。尚未实测飞书 |
| 快速判断应用能否在独立系统里运行 | Windows Sandbox | Electron 样例通过。一次只能运行一个实例，不适合让常驻飞书长期占用 |
| 仅希望多份用户数据互不干扰 | 优先验证应用自己的数据目录参数，再评估 USVFS | 重定向与访问控制需要分别验证。飞书已尝试访问原有的 LarkShell 目录 |

**目前还没有一个候选方案通过真实飞书的完整验收。** 下文的“通过”只覆盖指定实验。没有运行到测试步骤的记为“未测”，不能由相同退出码推断相同根因。详细条件和证据见[实验记录](isolation-experiments.md)。

## 我们想隔开什么

- 保留 Windows 原生客户端、正常输入法、消息通知和登录状态。网页版不符合使用体验要求，已排除。
- 飞书可以在自己的窗口内处理选择，但不应获知其他程序的划词、键鼠和窗口内容。宿主上没有浮窗，只能证明这个现象消失了。
- **剪贴板是明确允许的共享通道。** 复制到剪贴板的内容可能对飞书可见。验证划词时要先只选中、不复制，再单独验证复制粘贴。
- 尽可能把配置、缓存和下载写入指定目录。分别考察“默认写到哪里”“能否读原文件”“能否修改原文件”。这三个问题的答案可能不同。

## 隔离边界对比

表中描述机制能够提供的边界。涉及独立系统或会话时，假设宿主没有另一个飞书实例、辅助服务或额外开放的共享通道。

| 方案 | 宿主窗口、键鼠与划词 | 剪贴板 | 文件系统与注册表 | 主要缺口 |
| --- | --- | --- | --- | --- |
| 当前调试器 | 精确拦截已知 SelectionService，其他进程仍在宿主桌面 | 原生共享 | 沿用当前用户权限 | 进程脱离调试链或参数改变时可能漏拦 |
| 独立 Win32 Desktop | 默认钩子分离。实测同用户可重新连接默认桌面 | 同一窗口站共享 | 同用户、同一套路径 | 没有独立的用户或文件边界 |
| 独立 Window Station | 独立窗口站和桌面，访问仍受对象权限控制 | 原生分离，需桥接 | 仍取决于用户令牌 | 非交互窗口站不能直接切换显示，未实测 |
| 受限令牌 / 低完整性 | 取决于对象权限。成功初始化的探针仍能申请默认桌面钩子权限 | 取决于权限 | 能限制部分读写，不会自动改写路径 | 更强限制与 Electron 启动冲突 |
| Job Object | 可限制窗口句柄、原子表和桌面操作 | 可保留共享 | 不提供通用路径重定向 | UI 限制影响 Chromium。仍可单独用于进程树清理 |
| MXC ProcessContainer | 共用桌面。严格模式下测试窗口句柄不可用，未证明封锁所有全局输入 | 可配置，本轮请求禁止 | 路径策略可限制样例子进程读取；无透明重定向保证 | 飞书和 Electron 均未正常启动 |
| MXC IsolationSession | 独立用户、会话、窗口站和桌面 | 默认分离，需要桥接 | 依赖账户 ACL 和共享目录，网络不受该后端过滤 | 本机在加载用户配置时失败。可交互性未证实 |
| Windows Sandbox | 独立虚拟机，来宾通常只接收转发的输入和画面 | 可配置，实验中关闭 | 独立临时系统，可显式映射目录 | 单实例，关闭并销毁后丢失来宾状态 |
| Hyper-V 专用虚拟机 | 独立来宾系统，输入和画面经连接客户端传递 | 增强会话可重定向 | 独立持久磁盘和用户配置，可不共享宿主驱动器 | 需要安装、授权和维护来宾系统。网络和重定向通道仍须配置 |

[Win32 Desktop](https://learn.microsoft.com/en-us/windows/win32/winstation/desktops) 和任务视图里的虚拟桌面是不同机制。前者包含窗口及钩子，[Window Station](https://learn.microsoft.com/en-us/windows/win32/winstation/window-stations) 拥有剪贴板。线程调用 [SetThreadDesktop](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setthreaddesktop) 与用户看到的 [SwitchDesktop](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-switchdesktop) 也要区分。前者可能在不切屏的情况下成功。

## 兼容性和日常成本

| 方案 | 最小客户端或真实飞书 | 操作窗口与中文输入 | 登录状态 | 并发与资源 |
| --- | --- | --- | --- | --- |
| 当前调试器 | 当前仓库基线，按[实机对照](README.md#实机对照)验收 | 原生桌面 | 沿用原账号 | 开销小，检测到已有飞书会退出 |
| 独立 Desktop + 移除额外特权 + 调试器 | Electron 36.5.0 通过；飞书未测 | 需切换整张桌面或自制窗口代理。未测物理输入、IME 和弹窗 | 同账户，可尝试分目录 | 开销低。桌面可多建，飞书单实例机制仍可能冲突 |
| MXC ProcessContainer | WinForms 和子进程通过；Electron 和飞书均出现断点异常 | 测试窗口可见，自动替换中文文本不等于 IME 输入 | 可按权限开放原账号目录 | 进程级，不占 Windows Sandbox |
| MXC IsolationSession | 账户配置失败，未运行到 GUI | 原型设计为截屏回传和窗口内输入转发，未打通 | 可复用隔离账户，未验证飞书登录 | 共用内核，依赖系统开放相应能力 |
| Windows Sandbox | 默认 Chromium 沙盒下的 Electron 通过；飞书未测 | 交互桌面，输入法未测 | 重启与销毁不同；仅保留文件不能保证登录密钥可用 | 单实例限制实测成立 |
| Hyper-V | 只检查了宿主组件，未创建来宾 | 可先用 VMConnect；通知、音视频、IME 均需验收 | 持久虚拟磁盘，仍受飞书会话策略影响 | 可多虚拟机，内存和磁盘开销最高，未测性能 |

## 文件重定向可以独立选型

| 手段 | 能解决的问题 | 不能保证的事情 | 证据 |
| --- | --- | --- | --- |
| 修改 TEMP、TMP、APPDATA、LOCALAPPDATA | 影响遵守这些变量的程序 | Windows 已知文件夹 API 仍可返回原路径；容器也可能指定自己的临时目录 | 本机实测 |
| Chromium `--user-data-dir` | 指定 Chromium 配置路径 | 应用自有组件可能另寻位置。飞书仍请求原来的 `%APPDATA%\LarkShell` | Electron 核对路径并生成 Local State；飞书有拒绝日志 |
| ACL、受限令牌 | 对指定对象拒绝读或写 | 拒绝不会自动改写到另一条路径，应用可能崩溃 | 原生探针实测 |
| [MO2 的 USVFS](https://github.com/ModOrganizer2/usvfs) | 用户态 API Hook 为选定进程提供虚拟文件视图，合并多个来源、指定新文件的写入目标 | 合并可能露出原目录。不能假设既有文件自动写时复制，也不能当作安全边界 | 仅查源码，未与飞书、调试器或 Chromium 联试 |
| [MSIX 文件和注册表虚拟化](https://learn.microsoft.com/windows/msix/msix-containerization-overview) | 在受支持的位置提供按包管理的写入位置 | 不保证覆盖任意路径；需要验证打包、签名、自更新及兼容性 | 仅查文档 |
| 独立虚拟磁盘 | 在来宾内保留原生路径和完整用户配置 | 通过共享驱动器、剪贴板或网络主动交出的数据仍能跨界 | Hyper-V 待测 |

MO2 的[映射构建](https://github.com/ModOrganizer2/modorganizer/blob/master/src/organizercore.cpp)和[连接层](https://github.com/ModOrganizer2/modorganizer/blob/master/src/usvfsconnector.cpp)会指定递归目录映射与写入目标。[USVFS 接口](https://github.com/ModOrganizer2/usvfs/blob/master/include/usvfs/usvfs.h)中的 `LINKFLAG_CREATETARGET` 用于新建、移动、复制等操作。飞书更需要原账号目录完全不可见，因此若继续试验，必须覆盖同名文件、目录枚举、覆盖、改名、删除、子进程和重新启动后的行为。

## Hyper-V 值得先验证什么

建议先以一台专用虚拟机验证日常工作流，再决定是否开发窗口集成。建议起点为第二代虚拟机、4 个虚拟 CPU、4 GB 启动内存、8 GB 动态上限、80 GB 动态扩展 VHDX、启用安全启动与虚拟 TPM。配置是实验起点，没有实测资源数据。来宾需具备相应授权，参见 [Windows 11 虚拟机要求](https://learn.microsoft.com/en-us/windows/whats-new/windows-11-requirements)。

| 显示方式 | 客户端体验 | 额外工作及风险 |
| --- | --- | --- |
| [VMConnect 增强会话](https://learn.microsoft.com/en-us/windows-server/virtualization/hyper-v/enhanced-session-mode) | 在一个窗口里操作完整桌面，支持剪贴板、分辨率和设备重定向 | 先验证宿主设置和来宾远程桌面。关闭驱动器共享，按需开放音视频 |
| WPF 嵌入 RDP 控件 | 启动器提供标题栏和任务栏入口，来宾飞书最大化 | 仍是一张远程桌面。需处理认证、缩放、焦点、重连、弹窗与多显示器。未实现 |
| [RemoteApp](https://learn.microsoft.com/en-us/windows-server/remote/remote-desktop-services/remote-desktop-services-overview) | 独立应用窗口接近本地体验 | 先核对受支持的发布端和授权。不能假设普通 Windows 11 来宾可以直接发布 RemoteApp |

首轮只开放必要网络和剪贴板，优先验证文本、图片的双向复制。按来宾版本核对[剪贴板策略](https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-remotedesktopservices)，不要默认开放文件传输。分别测试断开连接、保存恢复、完整关机后重启。只要登录恢复、中文输入或消息通知不达标，就先处理这些问题，再投入无缝窗口开发。
