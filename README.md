[![build](https://github.com/wangyakuncop-sudo/TempCPU/actions/workflows/ci.yml/badge.svg)](https://github.com/wangyakuncop-sudo/TempCPU/actions/workflows/ci.yml)

# 系统监控（TempCPU）

Windows 任务栏左下角的桌面性能挂件：**2 行 × 3 列六格**，C# / .NET 8 WPF，自包含单文件，双击即用（无需安装 .NET）。

| 行 \ 列 | 列 1（网速） | 列 2（计算） | 列 3（GPU / 温度） |
|---|---|---|---|
| 第 1 行 | **↑ 上传（绿）** | CPU 使用率 | GPU 使用率 |
| 第 2 行 | **↓ 下载（红）** | 内存使用率 | **CPU 温度（橙）** |

- 使用率按阈值变色：CPU 默认 70 / 90，内存与 GPU 90 档同规则，可在设置中修改。
- 网速单位由 `B/s` 自动换算到 `TB/s`；温度异常时显示 `--`，GPU 计数器不可用时显示 `…`。
- 窗口：透明分层窗口、点击穿透（鼠标点不到）、置顶且不抢焦点、嵌在任务栏内、不响应 Win+D。
- 托盘：显示/隐藏、设置、点击穿透开关、退出；单实例；开机自启（HKCU Run）。
- CPU 温度直接读 AMD Zen 的 SMN 寄存器 `0x59800`（与 Linux `k10temp` 同一换算），**不依赖 HWiNFO 等任何闭源监控软件**。

## 目录结构

```
system-monitoring/                      源码与回归测试
  SystemMonitoring/                     WPF 主程序
    MainWindow.xaml(.cs)                六格渲染、托盘接口、调色板
    MainWindow.Sampling.cs              每秒采样调度（DispatcherTimer + Task.Run）
    MainWindow.WindowChrome.cs          分层窗口：穿透 / 置顶钩子 / Shell 归属 / 任务栏定位（P/Invoke）
    SettingsWindow.xaml(.cs)            阈值 / 主题 / 主色 / 自启 / 穿透
    Models/                             Settings、SystemSnapshot（6 个 record）
    Services/                           各路采样器与工具类（见下）
  SystemMonitoring.RegressionTests/     回归检查（dotnet run）
  scripts/                              图标生成、内存测量
release/                                发布包：exe（不入库）、驱动、安装脚本、设置
.github/workflows/ci.yml                构建 + 回归检查
NOTICE                                  第三方组件（WinRing0）声明
项目记忆.md                              开发/排障笔记（含性能与发布记录）
```

## 采样实现

| 指标 | 实现 |
|---|---|
| CPU / 内存 | `GetSystemTimes` 差分、`GlobalMemoryStatusEx` |
| GPU 使用率 | PDH `GPU Engine(*)\Utilization Percentage`，快通道每秒采；实例名按 LUID 匹配，零分配扫描 |
| 磁盘 / 显存 / 频率 | PDH 慢通道，每 5 秒采一次并缓存（界面上不显示这几项） |
| 网速 | 网卡字节差分；接口列表缓存 30 秒，`WM_DEVICECHANGE` 立即失效 |
| Wi-Fi SSID | `wlanapi.dll`，10 秒刷新 |
| CPU 温度 | WinRing0 驱动 → PCI 配置空间 → SMN `0x59800`，2 秒缓存 |

所有数据在本机读取，**不联网、不启动外部程序**。

## 构建与运行

```powershell
dotnet build system-monitoring\SystemMonitoring.sln -c Release
dotnet run   --project system-monitoring\SystemMonitoring.RegressionTests -c Release
```

自包含单文件发布（内存优先：关闭单文件压缩，私有内存约 100 MB）：

```powershell
dotnet publish system-monitoring\SystemMonitoring\SystemMonitoring.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=false `
  -p:DebugType=None -p:DebugSymbols=false `
  -o release
```

> 发布前先退出正在运行的挂件，否则 exe 被占用（MSB4018）。改回 `EnableCompressionInSingleFile=true` 体积可压到约 68 MB，但私有内存回到约 174 MB。

## 性能（本机实测，5 分钟稳态）

| 指标 | 数值 |
|---|---|
| 单次采样 | 1.02 ms / 3.3 KB 分配（优化前 13.1 ms / 250 KB） |
| CPU | 0.71 %（单核） |
| 私有内存 | 均值 104 MB；工作集 170–179 MB |

## 依赖

- **第三方**：仅 `WinRing0x64.sys`（openlibsys.org，modified BSD），只用于读温度；不装则温度显示 `--`，其余照常。
- **系统组件**：`pdh.dll`、`dxgi.dll`、`user32/kernel32`、`wlanapi.dll`。GPU 计数器由显卡驱动注册。
- **构建**：只依赖 .NET 8 SDK，没有任何 NuGet 包。

## 许可

- 本项目源码未声明开源许可证（默认保留所有权利）。
- `release/WinRing0x64.sys` 为第三方组件，许可与安全提示见 [NOTICE](NOTICE)。
