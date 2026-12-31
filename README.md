# Sunshine VDD Keeper

用于 Windows 笔记本的 Sunshine 合盖串流辅助工具集：合盖时自动创建 Parsec 虚拟显示器并设为 144Hz，开盖或 `SunshineService` 停止时自动移除；附带一个傻瓜式分辨率切换 UI。

> 本项目针对作者的本机环境开发和验证：Windows 11、ASUS 笔记本 + NVIDIA GeForce RTX 4050 Laptop GPU、Sunshine 安装在 `D:\Sunshine`、Parsec Virtual Display Driver 0.45 已安装；客户端为 OPPO Pad 4 Pro（3392×2400，7:5，最高 144Hz）。其他机器使用前请调整路径、分辨率和 Parsec VDD 支持的模式。

## 功能

- **合盖自动虚拟屏**：`SunshineService` 运行且笔记本合盖时，创建 `ParsecVDA` 虚拟屏，默认 **3200×1800@144Hz**。
- **开盖/停服务自动移除**：开盖或 `SunshineService` 停止时移除虚拟屏；Sunshine 重新运行后会自动恢复。
- **电源策略**：把当前电源方案的 AC/电池四项都设为合盖不操作、关屏从不、睡眠从不、休眠从不。
- **Sunshine 配置**：启用 `ensure_active`，关闭自动分辨率/刷新率/HDR 修改，不写死捕获设备，按主屏自动选择。
- **分辨率预设**：

| 预设 | 比例 | 适用场景 |
|---|---|---|
| 3200×1800 @144Hz | 16:9 | 最高清晰度；当前默认，宽度接近平板原生 3392 |
| 2560×1600 @144Hz | 16:10 | 黑边更小，GPU/码率压力更低 |
| 2560×1440 @144Hz | 16:9 | 16:9 均衡档 |
| 1920×1080 @144Hz | 16:9 | 最低负载 |

- **中文切换 UI**：桌面快捷方式 **Sunshine Mode Switcher**，显示服务/合盖/虚拟屏/目标模式，点击即切换。合盖状态下立即生效；开盖或虚拟屏未创建时先保存，下次合盖生效。
- **配置持久化**：目标模式保存在 `D:\Sunshine\vdd\mode.txt`，重启和重新登录后仍保留。

## 当前设计边界

keeper 目前是一个**登录计划任务 + 常驻轻量 watcher**，不是 Windows 服务：

- 虚拟屏的创建/移除严格跟随 `SunshineService` 运行状态和合盖状态；
- `SunshineService` 停止时，keeper 进程自身仍保留（用于自动恢复），只是进入空闲并移除虚拟屏；
- 没有改动 `SunshineService` 的依赖关系。服务方案为什么没有采用、以及遇到的两个 Windows 限制，见 [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)。

## 环境要求

- Windows 10/11 x64，PowerShell 5.1；
- Sunshine，默认路径 `D:\Sunshine`，服务名 `SunshineService`；
- 已安装 Parsec Virtual Display Driver，且 `Parsec Virtual Display Adapter` 设备存在。本仓库**不包含** Parsec 驱动、Sunshine 或任何第三方安装包；
- 安装/更新 keeper 需要管理员权限；切换分辨率的 UI 不需要管理员权限；
- 仅在 OPPO Pad 4 Pro 上以 144Hz 为目标测试，240Hz 对 144Hz 平板没有实际收益。

## 快速开始

1. 克隆仓库到一个目录，并确认 Sunshine、Parsec VDD 驱动已安装、`SunshineService` 正在运行。
2. 在**管理员 PowerShell** 中进入仓库目录。
3. 先应用电源策略和 Sunshine 配置：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\sunshine-lid-optimize.ps1
```

4. 安装 keeper 计划任务、复制 UI 并在桌面创建快捷方式：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\sunshine-vdd\setup-vdd-keeper.ps1 -SkipSunshineRestart
```

`-SkipSunshineRestart` 可避免同一次安装中重复重启 Sunshine；如果单独运行 setup 脚本，可以去掉它以让 Sunshine 重新枚举虚拟屏。

5. 合盖并等待 1–2 秒，然后在客户端上用 Moonlight 连接。可在主机查看 `D:\Sunshine\vdd\vdd.status` 或 Sunshine 日志确认。

> `sunshine-lid-optimize.ps1` 会把当前电源方案改为“合盖不操作、永不关屏/睡眠/休眠”（AC 和电池都生效），从而增加待机和合盖时的耗电与发热。脚本只修改当前电源方案；切换方案后需要重新运行。

## 切换分辨率

1. 双击桌面快捷方式 **Sunshine Mode Switcher**（或运行 `D:\Sunshine\vdd\SunshineModeSwitcher.exe`）。
2. 在 UI 中点选预设：
   - 合盖且虚拟屏正在使用时：立即切换，不重启 keeper 或 Sunshine；
   - 开盖 / 服务未运行 / 虚拟屏未创建时：写入目标，合盖后生效。
3. 也可以手动编辑 `D:\Sunshine\vdd\mode.txt`，格式为 `宽 高 刷新率`，例如 `3200 1800 144`。keeper 约每 0.5 秒检查一次；不支持的显示模式会被拒绝并恢复为上一个可用模式。

快速检查：

```powershell
Get-Content 'D:\Sunshine\vdd\vdd.status'
Get-Content 'D:\Sunshine\vdd\mode.txt'
```

正常合盖运行时，`vdd.status` 应包含类似：

```text
state=running
mode=3200x1800@144
target=3200x1800@144
service=running
lid=closed
internal=absent
```

## 文件结构

```text
.
├─ sunshine-lid-optimize.ps1       # 电源策略 + Sunshine 配置
├─ build.ps1                       # 从 C# 源码重新编译三个 exe
├─ sunshine-vdd/
│  ├─ ParsecVddCtl.cs              # VDD / lid / service / mode 逻辑（keeper + 诊断工具共用）
│  ├─ ParsecVddCtl.exe             # 控制台诊断工具
│  ├─ ParsecVddKeeper.exe          # 无窗口的用户会话 keeper
│  ├─ setup-vdd-keeper.ps1         # 管理员安装/更新脚本
│  ├─ SunshineModeSwitcher.cs      # WinForms 切换 UI 源码
│  └─ SunshineModeSwitcher.exe     # 切换 UI
├─ docs/
│  ├─ ARCHITECTURE.md              # 原理、状态机、设计取舍
│  ├─ OPERATIONS.md                # 安装、维护、卸载、排障
│  └─ TESTING.md                   # 本机验证记录与限制
├─ examples/mode.txt               # 模式文件示例
├─ CHANGELOG.md
└─ NOTICE.md
```

## 客户端建议（OPPO Pad 4 Pro）

- 平板屏幕最高 144Hz，因此 **240fps 没有显示收益**；保持主机 144Hz，把 Moonlight 帧率设为 144 FPS。
- 建议使用 HEVC；Wi‑Fi 7 / 5–6GHz 网络下可先试 30–50 Mbps（1080p）或 60–100 Mbps（3200×1800@144），按实际网络调整。
- 平板是 7:5，16:9 的 3200×1800 或 16:10 的 2560×1600 都会上下留黑边，这是屏幕比例差异，不是 VDD 故障；16:10 黑边更少。
- 3200×1800@144 的像素量约为 1080p 的 2.78 倍，RTX 4050 在游戏中渲染 1440p+ 会明显更吃力；以实际帧率/风扇表现选择。

## 常见问题

- **合盖没有虚拟屏**：确认 `SunshineService` 为 Running、`vdd.status` 中 `lid=closed`，检查 `D:\Sunshine\vdd\vdd.stop` 是否存在，以及计划任务 `SunshineVddKeeper` 是否正在运行。
- **模式没变**：检查 `mode.txt` 格式和 `vdd.status`；不支持的 VDD 模式会自动恢复。UI 的“虚拟屏”一栏显示实际 `mode`，目标一栏显示 `target`。
- **UI 打不开**：直接运行 `D:\Sunshine\vdd\SunshineModeSwitcher.exe`；桌面快捷方式应为 `%USERPROFILE%\Desktop\Sunshine Mode Switcher.lnk`。
- **Sunshine 日志检查**：查看 `Capture size`、`Desktop resolution`、`Display refresh rate`、`Requested frame rate`。

更多诊断、卸载、电源恢复和重建步骤见 [docs/OPERATIONS.md](docs/OPERATIONS.md)。

## 已验证内容

- 合盖 + Sunshine 运行 → 只创建 Parsec 虚拟屏；开盖 → 移除，只保留内屏；
- 1920×1080@144、2560×1600@144、3200×1800@144 的实际模式/捕获；
- 不重启 keeper 的模式热切换（3200×1800 → 2560×1600 → 3200×1800）；
- SunshineService 停止/启动事件被 keeper 检测；当前实现中 keeper 进程会继续常驻，但不会创建虚拟屏。

细节与日志摘录见 [docs/TESTING.md](docs/TESTING.md)。

## 已知限制

- keeper 仍是计划任务 watcher，不是 Windows 服务；服务方案的限制见架构文档。
- UI 为固定预设，且路径硬编码到 `D:\Sunshine\vdd`、副标题硬编码了 OPPO Pad 4 Pro；换机器需改 UI 源码并重新编译。
- 虚拟屏是通用 EDID 的 SDR 8-bit 软件显示设备，不具备物理屏的亮度/色域/校色/HDR/VRR 特性。
- 高分辨率 + 高帧率会同时增加 GPU 编码、游戏渲染、功耗和网络码率需求。

## 第三方与安全说明

- 本仓库**不包含** Sunshine、Parsec VDD 驱动、Sunshine 配置、Sunshine 日志、凭据或证书；
- 仓库中的 exe 均由本仓库源码构建，可用 `build.ps1` 重建；
- 协议参考与版权归各自项目所有，详见 [NOTICE.md](NOTICE.md)。

## 许可证

本项目采用 **MIT License**，详见 [LICENSE](LICENSE)。第三方依赖与协议参考的版权和许可证说明见 [NOTICE.md](NOTICE.md)。

## 文档

- [架构与设计取舍](docs/ARCHITECTURE.md)
- [操作、维护与排障](docs/OPERATIONS.md)
- [测试记录](docs/TESTING.md)
- [变更记录](CHANGELOG.md)
- [许可证](LICENSE)
- [第三方说明](NOTICE.md)
