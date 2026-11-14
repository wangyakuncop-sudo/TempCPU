# 系统监控（TempCPU）

Windows 任务栏左下角的桌面性能挂件：**2 行 × 3 列六格**，C# / .NET 8 WPF，自包含单文件，无需安装运行时。

| 行 \ 列 | 列 1（网速） | 列 2（计算） | 列 3（GPU / 温度） |
|---|---|---|---|
| 第 1 行 | **↑ 上传（绿）** | CPU 使用率 | GPU 使用率 |
| 第 2 行 | **↓ 下载（红）** | 内存使用率 | **CPU 温度（橙）** |

- 使用率按阈值变色（CPU 70/90、内存 75/90，可在设置中改）；网速单位由 B/s 到 TB/s 自动换算。
- 窗口：透明分层窗口、点击穿透（鼠标点不到）、置顶且不抢焦点、嵌在任务栏内、不响应 Win+D。
- 托盘菜单：显示/隐藏、设置、点击穿透开关、退出；单实例；开机自启（HKCU Run）。
- CPU 温度直接读 AMD Zen 的 SMN 寄存器 `0x59800`（与 Linux `k10temp` 同一换算），**不依赖 HWiNFO 等任何闭源软件**。

## 目录结构

```
system-monitoring/            源码与回归测试
  SystemMonitoring/           WPF 主程序（MainWindow / SettingsWindow / Models / Services）
  SystemMonitoring.RegressionTests/   采样与格式化回归检查（dotnet run）
  scripts/                    图标生成、内存测量脚本
release/                      发布包脚本与设置（可执行文件不入库，见下）
NOTICE                        第三方组件（WinRing0 驱动）声明
```

`release/system-monitor.exe`（约 154 MB）与 `release/WinRing0x64.sys` 中的可执行文件由源码构建/随驱动发布，**exe 不入库**（GitHub 单文件上限 100 MB）。

## 构建

```powershell
# 调试构建
dotnet build system-monitoring\SystemMonitoring.sln -c Release

# 回归检查（需本机可读硬件计数器）
dotnet run --project system-monitoring\SystemMonitoring.RegressionTests -c Release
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

> 发布前先退出正在运行的挂件，否则 exe 被占用（MSB4018）。`EnableCompressionInSingleFile=true` 可把体积压到约 68 MB，代价是私有内存回到约 174 MB。

## 性能（本机实测，5 分钟稳态）

| 指标 | 数值 |
|---|---|
| 采样开销 | 每秒 1.02 ms、分配 3.3 KB（一次性热点改造前为 13.1 ms / 250 KB） |
| CPU | 0.71 %（单核） |
| 私有内存 | 均值 104 MB；工作集 170–179 MB |

## 许可

- 本项目源码未声明开源许可证（默认保留所有权利）。
- `release/WinRing0x64.sys` 是第三方组件，许可以及安全提示见 [NOTICE](NOTICE)。
