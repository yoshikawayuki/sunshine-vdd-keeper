# Changelog

## v1.0.1 — 2027-01-01

### Documentation

- 添加 MIT License（`LICENSE`）。
- 在 `README.md` 和 `NOTICE.md` 中补充许可证说明，并保留 Parsec VDD 协议参考的 BSD-2-Clause 归属。

## v1.0.0 — 2027-01-01

### Added

- `sunshine-lid-optimize.ps1`：将当前电源方案的合盖/关屏/睡眠/休眠设为不操作/从不，并配置 Sunshine 使用自动选屏、关闭自动分辨率/刷新率/HDR 调整。
- `ParsecVddKeeper`：直接调用 Parsec VDD 驱动创建、保活和移除虚拟屏；监听合盖状态并查询 SunshineService。
- 自动模式：仅当 `SunshineService` 运行且笔记本合盖时创建虚拟屏；开盖或服务停止时移除。
- 144Hz 模式管理：创建虚拟屏后通过 Win32 显示 API 设置目标分辨率/刷新率；支持 `mode.txt` 热切换，失败时恢复上一个模式。
- `SunshineModeSwitcher`：中文 WinForms UI，支持 3200×1800、2560×1600、2560×1440、1920×1080 四个 144Hz 预设；安装脚本创建桌面快捷方式。
- `build.ps1`：使用 .NET Framework `csc.exe` 从源码重新构建全部可执行文件。
- 文档：README、架构、操作/排障、测试记录和第三方说明。

### Notes

- keeper 采用“登录计划任务 + 轻量 watcher”方案，而非 Windows 服务；服务依赖与 Session 0 限制见 `docs/ARCHITECTURE.md`。
- 当前默认分辨率为 3200×1800@144Hz，针对 OPPO Pad 4 Pro（3392×2400，7:5，144Hz）选择。
- 仓库不包含 Sunshine、Parsec VDD 驱动、本机配置、日志或凭据。
