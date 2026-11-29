# 本机服务管理器

**让 Agent 启动开发服务，关掉会话后继续跑。**

**[下载 Windows x64 安装包](https://github.com/isCoco0076/local-service-manager/releases/latest/download/LocalServiceManager-Setup-win-x64.exe)** · [查看所有版本](https://github.com/isCoco0076/local-service-manager/releases)

在 Windows 上用 Agent 开发时，可以让它通过本机服务管理器启动 Vite 前端、Python API 或 Java 后端。服务由 Windows 任务计划程序独立托管。Agent 会话、启动终端或管理器窗口关闭后，已启动的托管服务仍会继续运行。

比如第一次让 Agent 把项目的前端和后端登记好。之后直接打开桌面窗口，选中服务就能按原配置启动、停止或重启。后端启动失败时，点开这条服务就能看本次日志，无需再开 Agent 或回找原来的终端。

```mermaid
flowchart LR
    Agent["Agent · csm.exe"] --> Manager["本机服务管理器"]
    User["你 · 桌面窗口"] --> Manager
    Manager --> Services["由 Windows 任务计划程序托管的开发服务"]
```

## 界面预览

截图中的服务、路径、日志和性能数值均为演示数据。

![托管服务列表与整机性能概览，选中的 API 服务已通过健康检查](docs/screenshots/managed-services.png)

<details>
<summary>外部发现与分类</summary>

![外部发现列表，可按名称、路径、端口搜索，并查看服务的分类依据](docs/screenshots/external-discovery.png)

</details>

<details>
<summary>本次运行日志</summary>

![托管 API 的本次服务输出和管理日志](docs/screenshots/run-logs.png)

</details>

## 主要能力

- **启动配置可以复用**：保存程序、参数、工作目录、环境变量、端口和健康检查。Agent 用命令行操作，你用桌面窗口操作，双方使用同一份配置。
- **按服务控制启停**：支持单项或批量启动、停止、重启。重启会等待旧进程树退出、配置端口释放，再启动新实例。停止后配置仍留在列表里。
- **查看状态和本次日志**：能看到启动失败、运行状态、PID、端口和运行时长。若配置了健康地址，还能查看 HTTP 就绪结果。服务输出和管理日志按本次运行保留，桌面操作结果另行记录。
- **发现已经在运行的项目**：扫描监听端口和常见开发进程，支持按名称、路径、端口查找，可加备注、设置分类或忽略。已经由终端或 IDE 启动的服务，可以从「外部发现」保存托管配置，在下一次启动时交给管理器。
- **看整机负载**：窗口顶部显示 CPU、内存、磁盘活动、GPU 和网络收发速率。可见时约每 3 秒更新，最小化时暂停。整机概览有独立的采样周期。

## 和 Windows 任务管理器的分工

| 你要做什么 | Windows 任务管理器 | 本机服务管理器 |
| --- | --- | --- |
| 找出哪个进程占用资源 | 查看整机性能和各进程的占用 | 看整机概览，也能按项目查看已知服务及子进程的 CPU、内存 |
| 明天再启动同一套前后端 | 可以手动运行新任务 | 按名称复用保存的启动配置，Agent 和桌面都能启停 |
| 重启一个开发服务 | 找到相关进程并结束，再运行启动命令 | 选中服务重启，等待原进程树退出和端口释放 |
| 排查服务为什么没启动 | 查看进程是否存在及其资源占用 | 结合端口、就绪状态和本次输出定位，例如端口冲突或应用报错 |

需要排查整台机器时，用任务管理器看进程和系统细节。需要反复启动一个项目，或在 Agent 退出后继续管理它时，用这里保存的服务条目。

## 下载与安装

在 Windows 10 或 11 x64 上双击下载的 `LocalServiceManager-Setup-win-x64.exe`，确认安装后，从桌面打开「本机服务管理器」。安装包已包含桌面程序和命令行工具，无需编译。更新前请先关闭窗口并停止托管服务，原有配置和日志会保留。

在「管理器托管 → 添加服务」登记项目，保存后选中它并点击「启动」。

## 从源码构建

需要 Windows x64、.NET Framework 4.x、PowerShell 和 Windows 任务计划程序。在源码目录执行：

```powershell
.\build.ps1
.\Install.ps1 -Open
```

维护者可以运行 `./Build-Release.ps1 -Version 1.0.0` 生成安装包，产物在 `bin/release/`。

## 让 Agent 启动，你在桌面接手

`csm.exe` 位于当前用户的「文档」目录下的 `Codex\ServiceManager`。可以把这段话交给能在本机执行命令的 Agent：

> 请用本机服务管理器启动这个项目。先用 `csm.exe list` 和 `scan` 核对已有服务。已登记的复用标识，新的按项目实际命令和工作目录准备配置，用 `add` 登记。用 `start` 启动，核对端口和就绪状态，并告诉我服务标识、访问地址和日志怎么看。

首次使用时，可用内置演示体验命令行启动、桌面查看的流程。确认 `demo` 标识和端口 `18765` 未被占用，再运行：

```powershell
$csm = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Codex\ServiceManager\csm.exe'
& $csm init-demo
& $csm start demo
& $csm status demo
& $csm logs demo
```

关掉终端，再从桌面打开管理器。在「管理器托管」中选中「独立运行测试」，打开「运行日志 / 发现信息」查看输出。测试完成后，直接点击「停止」。

更多命令及接入方式见 [Codex 调用约定](guides/Codex调用约定.md)。

## 运行范围和数据位置

托管服务在当前 Windows 用户登录期间运行。注销或关机会结束这些进程。需要下次登录时恢复的服务，可在配置中启用「Windows 登录后自动启动」。

程序安装在当前用户的文档目录 `Codex\ServiceManager` 下。服务配置、状态、发现记录和日志也保存在这里。

## 本地检查

```powershell
.\build.ps1
.\tests\Check-ToolbarLayout.ps1
```

布局检查使用独立测试窗口，覆盖不同窗口尺寸、字体和分隔条约束。编译程序和验证产物放在 `bin/`。

## 许可证

本项目采用 [MIT 许可证](LICENSE)。你可以使用、修改和分发本项目，包括用于商业用途。分发时请保留版权及许可声明。
