# 测试记录

测试日期：2027-01-01。以下记录来自本机实际运行，不包含凭据或完整系统日志。

## 1. 测试环境

| 项目 | 值 |
|---|---|
| 系统 | Windows 11（NT 10.0.26300） |
| 独显 | NVIDIA GeForce RTX 4050 Laptop GPU |
| 核显 | AMD Radeon Graphics |
| 内屏 | AUO B156HAN15.H，1920×1080，约 144Hz |
| Sunshine | 2026.914.233613，安装于 `D:\Sunshine` |
| Parsec VDD | 0.45，`Root\Parsec\VDA` 设备存在 |
| 串流客户端 | OPPO Pad 4 Pro，3392×2400，7:5，最高 144Hz |
| keeper | 登录计划任务 `SunshineVddKeeper`，当前用户会话 |

## 2. 已验证

### 2.1 电源策略

运行 `sunshine-lid-optimize.ps1` 后，`powercfg /qh` 检查当前电源方案：

| 设置 | AC | DC |
|---|---|---|
| `LIDACTION` | 0 | 0 |
| `VIDEOIDLE` | 0 | 0 |
| `STANDBYIDLE` | 0 | 0 |
| `HIBERNATEIDLE` | 0 | 0 |

### 2.2 虚拟屏模式

以下模式实际运行成功（144Hz）：

| 分辨率 | 结果 |
|---|---|
| 1920×1080@144 | 创建、查询和 Sunshine 捕获正常 |
| 2560×1600@144 | 创建、查询正常；Sunshine 以该分辨率、144Hz 捕获 |
| 3200×1800@144 | 创建、查询正常；`ParsecVddCtl.exe mode` 返回 3200x1800@144 32bpp；Sunshine 以该分辨率、144Hz 捕获 |

观察到的状态片段（合盖、3200×1800）：

```text
state=running
mode=3200x1800@144
target=3200x1800@144
service=running
lid=closed
internal=absent
```

对应的 Sunshine 日志：

```text
Capture size       : 3200x1800
Desktop resolution [3200x1800]
Display refresh rate [144Hz]
Requested frame rate [144fps]
```

### 2.3 自动合盖/开盖

- 开盖状态：`lid=open`、`state=idle`、虚拟屏未创建，系统的活动监视器只剩内屏；
- 合盖状态：`lid=closed`、`state=running`、`internal=absent`，虚拟屏自动创建；
- 合盖后 Sunshine 日志出现 `Currently available display devices` 中的 `ParsecVDA`，无 `Failed to collect path source data`；
- 重新开盖后虚拟屏移除、内屏恢复。

### 2.4 实时模式切换

直接在虚拟屏运行时修改 `mode.txt`：

```text
3200 1800 144  ->  2560 1600 144  ->  3200 1800 144
```

不重启 keeper、不重启 Sunshine，3 秒内观察到：

- keeper PID 不变；
- `target` 和 `mode` 随请求变化；
- Sunshine 日志先后出现 `Capture size 2560x1600`、`Capture size 3200x1800`，均为 144Hz、请求 144fps。

### 2.5 跟随 SunshineService

停止后重新启动 `SunshineService`，keeper 状态按以下顺序变化：

```text
service=running  ->  service=stopped  ->  service=running
```

keeper 心跳保持连续，没有创建虚拟屏（测试时处于开盖状态）。在合盖状态下，虚拟屏由同一 `serviceRunning && !lidOpen` 条件控制；服务停止时会移除虚拟屏。

### 2.6 切换 UI

- `SunshineModeSwitcher.exe` 编译成功并在 `D:\Sunshine\vdd` 安装；
- 安装脚本在桌面创建 `Sunshine Mode Switcher.lnk`；
- UI 的写入逻辑与 2.4 的 `mode.txt` 切换路径一致，底层路径已验证。

**未完成项**：本次会话未自动点击 UI 做界面级验证（桌面自动化授权未响应）；UI 的窗口外观、按钮点击和 DPI 缩放需要使用者双击快捷方式实际确认。

## 3. 未验证/已知限制

- `2560×1440@144` 预设未单独采集日志；其他自定义模式或 240Hz 模式未在本机测试；
- OPPO Pad 4 Pro 仅支持最高 144Hz，240Hz 主机模式无显示收益，未采用；
- HDR、VRR/G-Sync、10-bit、物理面板色彩校准不适用于当前 Parsec VDD SDR 路径；
- 服务停止且虚拟屏正在使用时，虚拟屏移除逻辑与 2.5 相同（实际移除日志未单独采集）；
- 高分辨率 144fps 下的游戏性能、码率与发热未做量化基准测试；
- UI 在不同 DPI/缩放比例下的布局未逐项检查；
- 未修改 SunshineService 依赖，也未把 keeper 做成 Windows 服务（原因见 [ARCHITECTURE.md](ARCHITECTURE.md)）。
