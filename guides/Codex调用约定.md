# Codex 调用约定

本机服务管理器适合托管需要持续运行的本地开发服务。安装后按当前用户的文档目录组装命令路径。

```powershell
$csm = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Codex\ServiceManager\csm.exe'
& $csm list
& $csm scan
```

先对照项目目录、启动入口、端口和进程身份确认目标。已托管项目复用标识，未登记项目用 `add <配置文件>` 注册。配置需提供稳定的 `Id`、易读的 `Name`、可执行程序 `Executable`、启动参数、工作目录及适用的端口和健康地址。

- `start <id>` 启动，`status <id>` 检查过程状态和就绪结果，`logs <id>` 查看本次运行输出。
- `stop <id>` 停止。`restart <id>` 等旧实例退出且端口释放后启动新实例。`emergency-stop <id>` 强制结束该托管服务的进程组。
- 外部发现使用记录 ID 保存用途、分类和忽略规则。只在明确授权停止对应外部实例时，用刚扫描并核验的 `InstanceKey` 执行 `external-stop`。
- 桌面运行日志和 `logs` 保留最近一次运行的内容。桌面操作结果单独持久保存，方便核对启停记录。

启动后核对进程、监听和实际健康地址。将敏感配置保存在项目自己的本地环境设置中。
