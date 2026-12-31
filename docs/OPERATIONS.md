# 操作、维护与排障

## 1. 安装

必须在**管理员 PowerShell** 中执行。默认目录和路径：

- Sunshine：`D:\Sunshine`
- keeper 安装目录：`D:\Sunshine\vdd`
- 计划任务：`SunshineVddKeeper`
- 服务：`SunshineService`
- 桌面快捷方式：`%USERPROFILE%\Desktop\Sunshine Mode Switcher.lnk`

安装前确认：

```powershell
sc.exe query SunshineService
Test-Path 'D:\Sunshine\sunshine.exe'
# 应能看到 Parsec Virtual Display Adapter 设备
pnputil /enum-devices /class Display
```

步骤：

```powershell
# 1) 电源策略 + Sunshine 配置（会重启 SunshineService）
powershell -NoProfile -ExecutionPolicy Bypass -File .\sunshine-lid-optimize.ps1

# 2) keeper 任务 + 切换 UI + 桌面快捷方式（跳过重复重启）
powershell -NoProfile -ExecutionPolicy Bypass -File .\sunshine-vdd\setup-vdd-keeper.ps1 -SkipSunshineRestart
```

`setup-vdd-keeper.ps1` 会：

- 停止旧的 `SunshineVddKeeper` keeper（若存在）并等待其移除虚拟屏；
- 复制 keeper、控制台工具、UI 和源码到 `D:\Sunshine\vdd`；
- 如果 `mode.txt` 不存在，则用 `-Width/-Height/-RefreshRate`（默认 3200/1800/144）初始化；
- 注册登录计划任务并启动；
- 创建/覆盖桌面快捷方式；
- 检查 keeper 心跳，并打印当前显示模式（合盖且运行时）；
- 除非传入 `-SkipSunshineRestart`，否则重启 `SunshineService`。

注意：安装脚本不会重置已存在的 `mode.txt`。如果想套用新的默认模式，请先删除 `D:\Sunshine\vdd\mode.txt`，或者直接用 UI 切换。

## 2. 日常使用

- 开盖：虚拟屏自动移除，只有内屏；此时 `vdd.status` 为 `state=idle`。
- 合盖：若 `SunshineService` 正在运行，keeper 创建虚拟屏并设置 `mode.txt` 中的模式。
- 停止 SunshineService：虚拟屏移除，但 keeper 进程仍保留为 watcher；服务启动后自动恢复。
- 开流：Moonlight 中把 FPS 设为 144；平板端建议 HEVC。分辨率由主机虚拟屏决定，Moonlight 按比例显示/缩放。
- 退出 keeper：创建 `D:\Sunshine\vdd\vdd.stop` 后，keeper 会移除虚拟屏并退出，登录任务之后仍可在下次登录/手动启动时恢复（除非文件仍在）。正常使用不要创建这个文件。

## 3. 分辨率切换

### UI

运行桌面快捷方式 **Sunshine Mode Switcher**，或：

```powershell
& 'D:\Sunshine\vdd\SunshineModeSwitcher.exe'
```

- 合盖且虚拟屏 active：立即生效；
- 开盖 / 未创建虚拟屏：保存目标，下次创建时生效；
- 当前预设：3200×1800、2560×1600、2560×1440、1920×1080（全部 144Hz）；
- 顶部状态每 1 秒刷新。

### 直接改配置

`D:\Sunshine\vdd\mode.txt`：

```text
宽 高 刷新率
```

例如：

```text
2560 1600 144
```

keeper 约每 500 ms 读取一次并热切换；如果 VDD 不接受该模式，会把 `mode.txt` 恢复为切换前的模式，实际 `mode` 保持不变。

### 只改变当前活动虚拟屏（诊断）

```powershell
& 'D:\Sunshine\vdd\ParsecVddCtl.exe' setmode 2560 1600 144
& 'D:\Sunshine\vdd\ParsecVddCtl.exe' mode
```

注意：这不会修改 `mode.txt`；如果 keeper 的 target 仍是其他模式，下一次模式变更/重建可能会覆盖它。持久修改请用 UI 或 `mode.txt`。

## 4. 状态检查

```powershell
# keeper 状态（核心诊断文件）
Get-Content 'D:\Sunshine\vdd\vdd.status'

# 目标模式
Get-Content 'D:\Sunshine\vdd\mode.txt'

# Sunshine 服务状态
sc.exe query SunshineService

# keeper 计划任务
Get-ScheduledTask -TaskName SunshineVddKeeper |
    Select-Object TaskName,State,@{n='Principal';e={$_.Principal.UserId}}

# VDD 控制工具
& 'D:\Sunshine\vdd\ParsecVddCtl.exe' service SunshineService
& 'D:\Sunshine\vdd\ParsecVddCtl.exe' lid
& 'D:\Sunshine\vdd\ParsecVddCtl.exe' mode

# 当前显示输出
& 'D:\Sunshine\tools\dxgi-info.exe'
```

`vdd.status` 字段说明：

| 字段 | 含义 |
|---|---|
| `pid` / `heartbeat` | keeper 进程 ID 和最近一次心跳（约每秒更新） |
| `state` | `running`（虚拟屏存在）、`idle`（未创建）、`stopped`（keeper 退出） |
| `mode` | 虚拟屏实际模式，`n/a` 表示未创建 |
| `target` | keeper 当前目标模式 |
| `service` | `running` / `stopped` / `start-pending` 等 |
| `lid` | `open` / `closed` / `unknown` |
| `internal` | 活动监视器中是否仍有内屏 `AUOD2A2`（辅助诊断） |

## 5. 日志

- `D:\Sunshine\vdd\sunshine-vdd.log`：最近一次管理员安装脚本的 transcript；
- `D:\Sunshine\config\sunshine.log`：Sunshine 日志，关注：
  - `Capture size`
  - `Desktop resolution`
  - `Display refresh rate`
  - `Requested frame rate`
  - `Currently available display devices`
  - `Failed to collect path source data`
- UI 没有独立日志；它只是读写 `mode.txt` 和 `vdd.status`。

合盖串流成功的 Sunshine 日志应包含类似：

```text
Capture size       : 3200x1800
Desktop resolution [3200x1800]
Display refresh rate [144Hz]
Requested frame rate [144fps]
```

客户端实际请求的 FPS 由 Moonlight 设置决定；主机能提供 144Hz 不代表客户端会自动请求 144fps。

## 6. 常见故障

### 合盖后没有创建虚拟屏

1. 确认 `SunshineService` 为 Running，而不是 `Stopped`；
2. 检查 `vdd.status` 中 `lid=closed` 和 `service=running`；
3. 检查 `D:\Sunshine\vdd\vdd.stop` 是否存在（存在则 keeper 会停止自己）；
4. 检查计划任务 `SunshineVddKeeper` 是否正在运行；手动启动：

```powershell
Start-ScheduledTask -TaskName SunshineVddKeeper
```

5. 确认 Parsec VDD 驱动设备存在并且服务未被禁用；可以用 `ParsecVddCtl.exe version` 查询控制设备；
6. 如果当前是合盖但 `lid=unknown` 且 `internal=absent`，keeper 会用内屏缺失兜底创建虚拟屏；若仍不创建，检查任务是否被策略禁用/被安全软件拦截。

### 模式不变 / UI 超时

- 检查 `mode.txt` 内容是否严格为 `宽 高 刷新率`，例如 `3200 1800 144`；
- 查看 `vdd.status` 的 `target` 和 `mode`：如果 `target` 已变而 `mode` 未变，说明 VDD 拒绝了该模式（keeper 会恢复旧模式）；
- 确认使用的模式属于 Parsec VDD 支持的预设（本仓库验证过 1920×1080、2560×1600、3200×1800 的 144Hz）；
- 确认 keeper 的 `heartbeat` 仍在更新。

### UI 打不开或快捷方式丢失

直接运行：

```powershell
& 'D:\Sunshine\vdd\SunshineModeSwitcher.exe'
```

如果报缺少 .NET Framework，请安装 .NET Framework 4.x。桌面快捷方式丢失时，重新运行 `setup-vdd-keeper.ps1` 或手动创建指向 `SunshineModeSwitcher.exe` 的快捷方式。

### Sunshine 有虚拟屏但串流黑屏

- 确认 `SunshineService` 正在运行；
- 在 Sunshine 日志中确认它枚举到了显示器（`Currently available display devices`）；
- 确认 Moonlight 连接的是本机、端口未被防火墙拦截；
- 检查 `D:\Sunshine\config\sunshine.conf` 中是否残留旧的 `output_name`（若指向已经不存在的设备 ID，可能导致捕获失败）。当前脚本默认会移除 `output_name`；
- 若刚调整过分辨率，等 1–2 秒再重新连接客户端，避免显示拓扑切换期间建立会话。

### 分辨率过高导致卡顿/模糊

- 先提高 Moonlight 码率（HEVC）；3200×1800@144 可从 60–100 Mbps 试起；
- 检查网络：优先 Wi‑Fi 7 的 5/6GHz 或有线；
- 退回 2560×1600@144 或 2560×1440@144；
- 游戏渲染压力大时先降低游戏内部分辨率/画质，而不是一味提高串流分辨率。

## 7. 更新/重建

修改源码后：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

构建脚本使用 Windows 自带的 .NET Framework `csc.exe` 重新生成：

- `sunshine-vdd\ParsecVddCtl.exe`
- `sunshine-vdd\ParsecVddKeeper.exe`
- `sunshine-vdd\SunshineModeSwitcher.exe`

部署到本机（管理员）：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\sunshine-vdd\setup-vdd-keeper.ps1 -SkipSunshineRestart
```

已有 `mode.txt` 会被保留。

## 8. 卸载/恢复

以下操作需要管理员权限，且会停止并移除 keeper。

```powershell
# 让 keeper 先正常退出并移除虚拟屏
New-Item -ItemType File -Path 'D:\Sunshine\vdd\vdd.stop' -Force | Out-Null
Start-Sleep -Seconds 2

# 移除登录任务
Unregister-ScheduledTask -TaskName SunshineVddKeeper -Confirm:$false

# 移除桌面快捷方式
Remove-Item "$env:USERPROFILE\Desktop\Sunshine Mode Switcher.lnk" -ErrorAction SilentlyContinue

# 移除程序目录
Remove-Item 'D:\Sunshine\vdd' -Recurse -Force
```

恢复 Sunshine 配置：

- 主脚本每次修改前会在 `D:\Sunshine\config` 生成 `sunshine.conf.bak-yyyyMMdd-HHmmss` 备份；
- 选择修改前的备份覆盖 `sunshine.conf`，然后重启 `SunshineService`；
- 如果没有备份，手动删除 `dd_configuration_option` / `dd_resolution_option` / `dd_refresh_rate_option` / `dd_hdr_option` / `output_name` 等本工具添加的配置。

恢复电源策略（以下是本验证机的原始值，其他机器请以自己之前的 `powercfg /q` 结果为准）：

```powershell
powercfg /change monitor-timeout-dc 3
powercfg /change standby-timeout-dc 3
powercfg /change hibernate-timeout-dc 60
```

交流电原本就是从不关屏/睡眠/休眠，合盖动作原本就是“不采取任何操作”。

恢复后建议运行：

```powershell
powercfg /q SCHEME_CURRENT SUB_VIDEO VIDEOIDLE
powercfg /q SCHEME_CURRENT SUB_SLEEP STANDBYIDLE
powercfg /q SCHEME_CURRENT SUB_SLEEP HIBERNATEIDLE
powercfg /qh SCHEME_CURRENT SUB_BUTTONS LIDACTION
```

## 9. 自定义

- `sunshine-lid-optimize.ps1 -OutputName '{device_id}'` 可以重新固定捕获某块屏；默认空值表示不固定；
- `setup-vdd-keeper.ps1 -Width W -Height H -RefreshRate R` 只在 `mode.txt` 不存在时作为初始值；
- UI 的预设和副标题硬编码在 `SunshineModeSwitcher.cs` 的 `ModeSwitcherForm` 构造函数中；换其他平板/显示器时修改源码并用 `build.ps1` 重建；
- `setup-vdd-keeper.ps1` 的 `-InstallDir` 可改安装目录，但 UI 里默认写死了 `D:\Sunshine\vdd` 路径，改目录时需要同步修改 `SunshineModeSwitcher.cs` 的 `StatusPath` / `ModePath`。
