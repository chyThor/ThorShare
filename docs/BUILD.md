# 构建与测试

本项目使用 Windows x64、PowerShell 7.2 或更高版本、Visual Studio 2022 的 C++ 桌面开发工具、Windows SDK、Roslyn 和 .NET Framework 4.8。Rust 目标为 x86_64-pc-windows-msvc，本次构建使用 Rust 1.101.0。Python 测试使用 3.12，不需要第三方模块。

在源码根目录运行以下命令。构建脚本会根据 Visual Studio 和 Windows SDK 的安装信息定位编译器。常规构建会由 Cargo 下载 [Cargo.lock](../src/rust/Cargo.lock) 锁定的依赖。

```powershell
pwsh -NoProfile -File .\Build.ps1 -Test
python .\tests\duplex.py
python .\tests\Categories.py
```

构建结果在 `bin`。从 `ThorDesk.exe` 启动，托盘会管理 `ThorPanel.exe` 和 `ThorReceiver.exe`。只想构建程序可以省略 `-Test` 和两条 Python 命令，Rust 单元测试和回环自测仍会执行。

- 构建需要含 `Windows.winmd` 的 Windows SDK（建议 10.0.26100 或兼容版本）。`src/Networks.cs` 只读查询 Windows 的实体网卡、隐藏的系统无线接口和当前网络标识。移动热点状态由 Windows 提供。上述自动测试不在真实网卡上监听，防火墙规则只在内存中检查。
- `src/rust/crates/nekodrop-huaweishare` 处理设备发现与传输。测试覆盖实际掩码、三条路径上的 UDP 和 TCP 分发、重复设备、发送前路径变化、两种文件连接类型和可见性超时。`tests/lan_paths.rs` 在四个回环地址上模拟三条电脑连接和一台手机，双向校验实际来源地址与文件内容。
- `tests/PanelTest.cs` 离屏渲染面板到 `previews`，并模拟热点、VPN、虚拟机、网络标识变化、传输期间新增网卡和关闭接收。Python 脚本在回环地址上检查拒绝、取消、连续接收、文件分类和文件内容。
- `src/rust/crates/nekodrop-huaweishare/tests/card_metadata.rs` 在本地核对确认前的类别、扩展名统计、发送方名称和确认后的原文件名。手机最终选择什么图标要看真机确认页。

## 发布源码

[版本页](https://github.com/chyThor/ThorShare/releases/tag/v1.7.1)的 Source code 包含本项目的源码和构建脚本。另附的 crates 压缩包包含锁定的第三方源码包，每个 .crate 都可以按 Cargo.lock 的 checksum 字段核对 SHA-256。Windows 便携版用户只需下载 win-x64 压缩包。

请从干净源码构建。运行后的 `state`、本机配置、收件、日志和测试输出都不应进入发布包。
