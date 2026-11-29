# 本机服务管理器

用于 Windows 本机开发环境。可以发现 Python、Java、Node、Vite 等进程和监听端口，将服务加入托管，并在桌面窗口或命令行中查看状态、运行时长和本次运行日志。

托管服务由当前登录用户的 Windows 任务计划和独立监督进程运行。关闭管理器窗口或启动它的终端，托管服务仍可继续运行。Windows 注销或关机会结束这些进程，服务可以按需设置登录自启。

主窗口顶部显示整机 CPU、内存、磁盘活动、GPU 和网络收发速率。窗口可见时约每 3 秒采样，最小化时暂停。整机性能与服务列表自动刷新分别运行。

## 构建和安装

需要 Windows x64、.NET Framework 4.x、PowerShell 和 Windows 任务计划程序。在仓库根目录执行：

```powershell
.\build.ps1
.\Install.ps1 -Open
```

程序安装在当前用户的文档目录下的 `Codex\ServiceManager`，并创建“本机服务管理器”桌面快捷方式。配置、运行状态、发现记录和日志存放在安装目录中。安装程序只安装管理器，服务由用户按需登记。

## 命令行

```powershell
$csm = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Codex\ServiceManager\csm.exe'
& $csm list
& $csm scan
& $csm help
```

`list` 查看已托管服务，`scan` 发现外部进程。可用 `start`、`stop`、`restart` 和 `logs` 操作指定的托管标识。桌面支持按名称、路径和端口搜索，保存用途、指定分类及忽略发现记录。扫描到的外部服务保持原启动方式，需配置托管并重新启动后才由管理器运行。

更多命令见 [Codex 调用约定](guides/Codex调用约定.md)。

## 本地检查

```powershell
.\build.ps1
.\tests\Check-ToolbarLayout.ps1
```

布局检查使用独立测试窗口，覆盖不同窗口尺寸、字体和分隔条约束。编译程序和验证产物放在 `bin/`。
