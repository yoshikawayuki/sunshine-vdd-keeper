# 架构与设计取舍

## 1. 问题

在笔记本上使用 Sunshine 串流时，合盖会出现两个独立问题：

1. **电源超时**：电池模式下原本会自动关屏、睡眠和休眠；
2. **显示目标消失**：合盖后内屏被系统/固件从活动显示拓扑中移除，Sunshine 的可用显示设备列表变为空，日志反复出现：

```text
Currently available display devices:
[]
Failed to collect path source data or none was available!
```

此时即使网络和编码器正常，Sunshine 也没有可捕获的桌面。

## 2. 目标与非目标

目标：

- 合盖且 Sunshine 服务运行时，为 Sunshine 提供稳定的 144Hz 捕获目标；
- 开盖或停止 SunshineService 时，不保留多余的虚拟屏；
- 用户可以在几个分辨率预设间快速切换；
- 尽量不修改 Sunshine 自身程序，不依赖联网下载。

非目标：

- 不把 keeper 做成 Windows 服务（原因见第 6 节）；
- 不修改 Sunshine 服务依赖关系；
- 不替代 Sunshine / Moonlight 客户端设置；
- 不解决 HDR、VRR、物理屏校色等显示质量问题。

## 3. 组件

```text
SunshineService 状态 ─┐
合盖状态（电源通知） ──┼─> ParsecVddKeeper（计划任务，用户会话）
mode.txt（UI 写入） ──┘        │
                               ├─ Parsec VDD IOCTL：添加/移除/保活虚拟屏
                               ├─ Win32 显示 API：查询/设置模式（144Hz）
                               └─ 写入 vdd.status、读取/恢复 mode.txt

SunshineService ──> Sunshine.exe ──> 捕获当前主屏
SunshineModeSwitcher.exe ──写 mode.txt / 读 vdd.status──> Keeper
```

### 3.1 `sunshine-lid-optimize.ps1`

- 修改当前电源方案：
  - `LIDACTION = 0`（不采取任何操作），AC/DC 各一次；
  - `VIDEOIDLE = 0`（从不关屏）；
  - `STANDBYIDLE = 0`（从不睡眠）；
  - `HIBERNATEIDLE = 0`（从不休眠）。
- 备份并更新 `D:\Sunshine\config\sunshine.conf`：
  - `dd_configuration_option = ensure_active`；
  - `dd_resolution_option = disabled`；
  - `dd_refresh_rate_option = disabled`；
  - `dd_hdr_option = disabled`；
  - 默认不设置 `output_name`，让 Sunshine 捕获主屏。
- 重启 `SunshineService` 使配置生效。

禁用 Sunshine 的自动分辨率/刷新率/HDR 的原因：

- 由 keeper 统一控制显示模式，避免 Sunshine 在开流时尝试切到不支持的客户端刷新率（例如 120Hz 不在 Parsec VDD 的 1080p 预设中）；
- 采集端只需要跟随当前主屏分辨率；客户端分辨率由 Moonlight 侧缩放/适配。

### 3.2 `ParsecVddKeeper.exe`

由 `ParsecVddCtl.cs` 编译的无窗口版本，在用户会话中运行。

运行中的主循环：

- 约每 50 ms 向 VDD 驱动发送 `UPDATE` 保活；
- 约每 500 ms 查询一次 `SunshineService` 状态；
- 约每 500 ms 检查 `mode.txt` 是否变化；
- 约每 1 秒写一次 `vdd.status` 心跳。

显示模式切换通过 `EnumDisplaySettingsExW` / `ChangeDisplaySettingsExW` 实现；不支持的组合会在写入配置后被拒绝并恢复上一个可用目标。

### 3.3 `ParsecVddCtl.exe`

同一个 C# 源码编译的控制台程序，提供诊断命令：

```text
version                 # 查询 Parsec VDD 驱动版本
lid                     # 注册合盖通知并读取当前状态
service [name]          # 查询服务状态
list                    # 枚举显示适配器/监视器
mode                    # 查询 Parsec 虚拟屏当前模式
setmode [w h hz]        # 在当前活动的虚拟屏上设置模式
```

默认目标模式为 `3200×1800@144`，与 keeper 一致。

### 3.4 `SunshineModeSwitcher.exe`

WinForms 中文 UI：

- 通过 `status` 文件显示服务、合盖、虚拟屏实际模式和目标模式；
- 点击预设时向 `D:\Sunshine\vdd\mode.txt` 写入 `宽 高 刷新率`；
- 不直接调用 Parsec VDD、不重启任务、不需要管理员权限；
- 当前预设：3200×1800、2560×1600、2560×1440、1920×1080，均为 144Hz。

UI 与 keeper 使用文件作为解耦接口：UI 不需要知道 VDD 句柄或锁；keeper 负责校验和执行。

## 4. 状态机

keeper 的关键判断只有一句：

```text
wantVdd = (SunshineService 状态 == running) && (合盖状态 == closed)
```

状态表：

| SunshineService | 合盖 | 虚拟屏 | keeper |
|---|---|---|---|
| Running | 是 | 创建并保持，模式由 `mode.txt` 决定 | 运行，持续保活 |
| Running | 否 | 移除 | 运行，空 idle |
| Stopped / 不可用 | 任意 | 移除 | 继续作为 watcher 存在，保持 idle |
| keeper 停止文件 `vdd.stop` 存在 | 任意 | 移除 | keeper 退出（下次登录任务可再次启动） |

状态切换：

- 服务从停止变为运行，且当前合盖：创建 VDD，设置目标模式；
- 服务停止：`wantVdd=false`，移除 VDD；
- 开盖：移除 VDD，恢复内屏；
- 合盖：创建 VDD；
- keeper 退出（停止文件、任务被结束）：关闭 VDD 句柄前移除虚拟屏。

合盖状态识别：

1. 首选 `PowerSettingRegisterNotification` 注册 `GUID_LIDSWITCH_STATE_CHANGE`（`{BA3E0F4D-B817-4094-A2D1-D56379E6A0F3}`）；
2. 数据为 0/1（0=合盖，1=开盖），回调线程只更新原子状态；
3. 如果状态未就绪，用活动监视器中是否存在内屏 `AUOD2A2` 作为兜底（合盖时内屏不再出现在活动监视器中）。

## 5. 显示模式

本项目在 Parsec VDD 0.45 上验证过以下 144Hz 模式：

- 1920×1080
- 2560×1600
- 3200×1800

当前默认选择 **3200×1800@144** 的原因：

- OPPO Pad 4 Pro 屏幕为 3392×2400（7:5），**最高 144Hz**；
- Parsec VDD 的 16:9 144Hz 预设中，3200×1800 是宽度不超过平板原生 3392 的最高预设；再升到 3840×2160 会被平板缩小，且不会更清晰；
- 2560×1600 是 VDD 在 144Hz 下分辨率更高的 16:10 预设，上下黑边更少；
- 2560×1440 是更均衡的 16:9 档位；
- 240Hz 对这块只有 144Hz 的平板没有可见收益，只会增加编码/解码和网络负担。

模式列表来自 Parsec VDD 官方支持的预设，而不是允许任意分辨率。4K 16:9、3:2 等模式若不在 VDD 预设中，`setmode` 会拒绝。

## 6. 为什么当前不是 Windows 服务

曾评估过把 keeper 做成 Windows 服务的方案，但有两个硬限制：

1. **服务依赖的方向**
   - 如果让 `SunshineService` 依赖 keeper 服务，启动 Sunshine 时 SCM 会先启动 keeper；
   - 但停止 `SunshineService` 时 SCM 不会自动停止 keeper（依赖关系主要用于启动和停止依赖项，不会反向自动清理）；
   - 因此需要 keeper 服务自己轮询 SunshineService 并自我停止，或者使用额外的服务触发器。

2. **Session 0 隔离**
   - Windows 服务运行在 Session 0，不能直接操作用户桌面的显示模式/显示设备；
   - 真正做成服务时，服务还需要在用户会话中拉起一个 worker（类似 Sunshine 自己的 `sunshinesvc`）来管理 VDD 和 144Hz；
   - 这会增加服务包装器、用户会话启动、依赖关系恢复等多层故障点。

曾尝试用“服务状态事件”让计划任务跟随服务启动：计划任务 EventTrigger 订阅 Service Control Manager 7036。实测该主机 System 日志未记录 SunshineService 的 7036 事件，临时探测任务的触发器不会触发，因此不可靠。

当前保留的方案是：

- 虚拟屏的**存在和模式**跟随服务状态与合盖状态；
- keeper 进程仍是登录计划任务，在服务停止后保持为轻量 watcher；
- 不修改 SunshineService 依赖，降低把 Sunshine 一起弄坏的风险。

如果将来确实需要严格的进程生命周期（服务启动才启动 keeper、服务停止即结束进程），可以考虑“Windows 服务包装器 + 用户会话 worker”的完整方案，但需要接受服务依赖、异常恢复和额外进程的复杂度。

## 7. 数据文件

默认目录：`D:\Sunshine\vdd`

| 文件 | 说明 | 是否提交 |
|---|---|---|
| `mode.txt` | 目标模式 `宽 高 刷新率`，UI 写入 | 否，安装脚本首次生成 |
| `vdd.status` | keeper 状态/心跳/当前模式/服务/lid | 否 |
| `vdd.stop` | 创建后 keeper 移除虚拟屏并退出 | 否 |
| `sunshine-vdd.log` | setup 脚本 transcript | 否 |
| `ParsecVddCtl.cs` 等 | 源码、安装脚本 | 是 |

## 8. 故障处理原则

- 显示模式切换失败：恢复 `mode.txt` 中上一个可用目标，保留旧显示模式；
- 移除失败：错误写入 stderr/状态，继续关闭句柄；
- 状态文件写入失败：不影响 VDD 保活，下一次心跳重试；
- 停止文件存在：先移除 VDD 再退出，避免退出后残留虚拟屏；
- 服务不可用：不会创建 VDD；keeper 仍在等待，后续可通过服务运行状态自动恢复。

## 9. 其它限制

- 虚拟屏是 Parsec VDD 的软件显示设备，颜色为 SDR 8-bit，不具备实体面板的亮度、HDR、VRR、校色/色彩配置等特性；
- 3200×1800@144 需要更高的 GPU 渲染和网络码率，游戏帧率取决于 RTX 4050 在游戏中的实际表现；
- 平板为 7:5，任何 16:9/16:10 模式都会上下留黑边；
- 本项目不包含 Sunshine 或 Parsec VDD 的安装、升级和驱动分发。
