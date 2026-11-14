# 系统监控

> 当前挂件为 **2 行 × 3 列六格**：↑上传 / ↓下载、CPU 占用、GPU 占用、内存占用、CPU 温度。
> GPU 显存、磁盘速率、CPU 频率仍在采集（每 5 秒一次）但不在挂件上显示；本文下面的监控项列表是早期多行版设计。

一个面向 Windows 10/11 的轻量桌面性能小组件。它沿用 `time-flow-desk` 的毛玻璃卡片、多屏吸附和桌面窗口行为，但只保留当前系统状态，不保存历史曲线。

## 监控项目

界面按以下顺序排列：

1. CPU 总体占用与处理器名称
2. 物理内存占用与已用/总量
3. 每块物理 GPU 的显存占用（独显使用专用显存；核显使用共享显存）
4. 所有固定磁盘的合计读取/写入速度
5. 每个已连接 U 盘或移动硬盘的读取/写入速度
6. 物理以太网的合计上传/下载速度（排除虚拟网卡）
7. 当前 Wi-Fi 的 SSID 与上传/下载速度

磁盘与网络速率统一按 1024 自动换算为 `B/s`、`KB/s`、`MB/s`、`GB/s`。设备接入或拔出后，界面动态增删对应行。

## 状态颜色

| 指标 | 绿色 | 黄色 | 红色 |
|---|---:|---:|---:|
| CPU | `< 70%` | `70–89%` | `≥ 90%` |
| 内存/显存 | `< 75%` | `75–89%` | `≥ 90%` |

默认阈值可在设置中修改。固定状态色为绿色 `#22C55E`、黄色 `#F59E0B`、红色 `#EF4444`。

## 窗口能力

- 深色、浅色、跟随系统、透明主题，以及六种主色
- 当前屏幕边缘吸附与多屏相对位置记忆
- 托盘显示/隐藏、设置和退出
- 开机自启（默认开启）
- 窗口置顶、桌面模式、点击穿透
- Win+D 后保持在桌面上
- 380 DIP 固定宽度；高度最大为当前屏幕工作区的 80%，超出后滚动
- 隐藏到托盘后暂停周期采集，恢复显示时立即采样

## 技术实现

- .NET 8 WPF，无第三方运行时依赖
- CPU/内存：Windows 原生系统 API
- GPU：DXGI 物理适配器枚举 + PDH GPU Adapter Memory 计数器
- 磁盘：PDH PhysicalDisk 计数器 + Storage Device Descriptor
- 网络：网卡累计字节差分；SSID 通过 Native Wi-Fi API 获取
- 热插拔：监听 `WM_DEVICECHANGE` 后重建硬件计数器

所有数据都在本机读取和显示，不发送到网络。

## 构建和运行

```powershell
dotnet build SystemMonitoring.sln -c Release
dotnet run --project SystemMonitoring
```

运行回归检查：

```powershell
dotnet run --project SystemMonitoring.RegressionTests -c Release
```

推荐发布方式是框架依赖单文件，符合 100 MB 专用工作集目标；目标机需要安装 [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)：

```powershell
dotnet publish SystemMonitoring\SystemMonitoring.csproj -c Release -r win-x64 `
  --self-contained false `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -o artifacts\publish\memory-efficient-win-x64
```

发布产物会生成到 `artifacts\publish\memory-efficient-win-x64`；该目录已从 Git 中排除。

如果目标机不能安装 .NET，可发布为自包含单文件（内存优先：**关闭单文件压缩**）：

```powershell
dotnet publish SystemMonitoring\SystemMonitoring.csproj -c Release -r win-x64 `
  --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=false `
  -p:DebugType=None -p:DebugSymbols=false `
  -o artifacts\publish\win-x64
```

`EnableCompressionInSingleFile=false` 让托管程序集从文件映射而不是解压进私有内存：exe 154 MB，私有内存约 100 MB。
改成 `true` 则 exe 68 MB，但私有内存回到约 174 MB（压缩数据解压后留在进程私有内存中）。

设置保存在 **exe 同目录** 的 `settings.json`（便携，随发布目录携带）；崩溃日志在 `%APPDATA%\system-monitor\crash.log`。

## 内存目标

验收口径是任务管理器中的专用工作集：稳定运行 5 分钟后不超过 100 MB，并且持续运行时没有单调增长趋势。监控器不保存历史数据、复用 PDH 查询，并在隐藏时停止采样。

本机验收结果（2×3 六格挂件，60 秒实测，2026-11-08 优化后）：

- 自包含单文件（关闭压缩）：5 分钟稳态 CPU **0.707 %**（单核）、私有内存 **100.9–109 MB（均值 104.1）**、工作集 170–179 MB，30 s→300 s 增长仅 +2.1 MB（震荡，无单调趋势）。
- 同一构建（开启压缩）：工作集 291 MB / 私有内存 174 MB，CPU 相同——压缩只影响内存与体积。
- 采样开销：每秒 `Sample()` 1.05 ms / 3.3 KB 分配（优化前 13.1 ms / 250 KB）。
- 剩余 CPU 约 0.8 % / 单核来自 WPF 分层窗口每秒一次软件合成（关掉界面刷新可降到 0.41 %），属于「透明 + 每秒刷新」的固有成本。
