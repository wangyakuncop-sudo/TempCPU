using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Documents;
#if DEBUG
using System.IO;
using System.Windows.Media.Imaging;
#endif
using System.Windows.Threading;
using Microsoft.Win32;
using SystemMonitoring.Models;
using SystemMonitoring.Services;
using WinForms = System.Windows.Forms;

namespace SystemMonitoring;

public partial class MainWindow : Window
{
    private readonly Settings _settings;
    private readonly SettingsService _settingsService;
    private readonly SystemMonitorService _monitor = new();
    private readonly DispatcherTimer _timer;
    private Palette _palette;
    private SystemSnapshot? _lastSnapshot;
    private bool _sampleInProgress;
    private bool _allowClose;
    private bool _loaded;
    private IntPtr _winEventHook;
    private WinEventDelegate? _winEventDelegate;

    private static readonly SolidColorBrush TemperatureValueBrush = CreateBrush(0xEA, 0x58, 0x0C); // 温度数值：橙
    private Effect? Glow => null; // 全透明下关闭投影，文字更锐利

    public MainWindow(Settings settings, SettingsService settingsService)
    {
        InitializeComponent();
        _settings = settings;
        _settingsService = settingsService;
        _palette = Palette.FromSettings(settings);
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _timer.Tick += async (_, _) => await SampleAsync();
        ApplyPalette();
        ApplyPlaceholderMetrics();
        PositionInTaskbar();
    }

    private static SolidColorBrush CreateBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (!_loaded)
        {
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            _loaded = true;
        }
        PositionInTaskbar();
        StartSampling();
        await SampleAsync();
    }

    private void Window_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!_loaded) return;
        if (IsVisible)
            StartSampling();
        else
            StopSampling();
    }

    private void ApplyPlaceholderMetrics()
    {
        SetCellText(NetUpLabel, NetUpValue, "--");
        SetRunText(NetUpUnit, "");
        SetCellText(NetDownLabel, NetDownValue, "--");
        SetRunText(NetDownUnit, "");
        SetCellText(CpuPctLabel, CpuPctValue, "--");
        SetCellText(MemLabel, MemValue, "--");
        SetCellText(GpuLabel, GpuValue, "--");
        SetCellText(CpuTempLabel, CpuTempValue, "--");
    }

    private void ApplySnapshot(SystemSnapshot snapshot)
    {
        double totalUp = (snapshot.Ethernet.UploadBytesPerSecond ?? 0) + (snapshot.Wifi.UploadBytesPerSecond ?? 0);
        double totalDown = (snapshot.Ethernet.DownloadBytesPerSecond ?? 0) + (snapshot.Wifi.DownloadBytesPerSecond ?? 0);
        bool anyNetwork = snapshot.Ethernet.Connected || snapshot.Wifi.Connected;

        var up = RateFormatter.Split(anyNetwork ? totalUp : null);
        SetCellText(NetUpLabel, NetUpValue, up.Number, ThresholdPolicy.NormalBrush);
        SetRunText(NetUpUnit, up.Unit.Length > 0 ? " " + up.Unit : "");
        var down = RateFormatter.Split(anyNetwork ? totalDown : null);
        SetCellText(NetDownLabel, NetDownValue, down.Number, ThresholdPolicy.CriticalBrush);
        SetRunText(NetDownUnit, down.Unit.Length > 0 ? " " + down.Unit : "");

        SetCellText(
            CpuPctLabel,
            CpuPctValue,
            FormatPercent(snapshot.Cpu.Percent),
            snapshot.Cpu.Percent.HasValue
                ? ThresholdPolicy.BrushFor(snapshot.Cpu.Percent.Value, _settings.CpuWarningThreshold, _settings.CpuCriticalThreshold)
                : null);

        SetCellText(
            MemLabel,
            MemValue,
            FormatPercent(snapshot.Memory.Percent),
            snapshot.Memory.Percent.HasValue
                ? ThresholdPolicy.BrushFor(snapshot.Memory.Percent.Value, _settings.MemoryWarningThreshold, _settings.MemoryCriticalThreshold)
                : null);

        SetCellText(
            GpuLabel,
            GpuValue,
            FormatPercent(snapshot.GpuCorePercent),
            snapshot.GpuCorePercent.HasValue
                ? ThresholdPolicy.BrushFor(snapshot.GpuCorePercent.Value, _settings.MemoryWarningThreshold, _settings.MemoryCriticalThreshold)
                : null);

        SetCellText(CpuTempLabel, CpuTempValue, FormatTemperature(snapshot.TemperatureCelsius), TemperatureValueBrush);
    }

    private void SetCellText(Run label, Run value, string text, Brush? valueBrush = null)
    {
        if (!ReferenceEquals(label.Foreground, _palette.SecondaryText))
            label.Foreground = _palette.SecondaryText;
        SetRunText(value, text);
        Brush brush = valueBrush ?? _palette.PrimaryText;
        if (!ReferenceEquals(value.Foreground, brush))
            value.Foreground = brush;
    }

    /// <summary>
    /// 文本未变化时跳过赋值：Run.Text 赋值会触发一次文本布局与分层窗口重绘，
    /// 每秒一次的无变化重绘是挂件空闲时的主要 CPU 开销。
    /// </summary>
    private static void SetRunText(Run run, string text)
    {
        if (!string.Equals(run.Text, text, StringComparison.Ordinal))
            run.Text = text;
    }

    private static string FormatPercent(double? percent)
        => percent.HasValue ? $"{Math.Round(percent.Value)} %" : "…";

    private static string FormatTemperature(double? celsius)
        => celsius.HasValue ? $"{Math.Round(celsius.Value)} °C" : "--";

    public void ShowFromTray()
    {
        Show();
        AttachToShellDesktop();
        ExcludeFromMinimizeAll();
        ApplyWindowMode();
        Activate();
        _ = SampleAsync();
    }

    public void HideToTray()
    {
        StopSampling();
        Hide();
        PersistPosition();
    }

    public void OpenSettings()
    {
        var dialog = new SettingsWindow(_settings);
        if (dialog.ShowDialog() != true) return;

        _settingsService.Save(_settings);
        _palette = Palette.FromSettings(_settings);
        ApplyPalette();
        ApplyClickThrough();
        ApplyWindowMode();
        if (!string.Equals(Environment.GetEnvironmentVariable("SYSTEM_MONITOR_DISABLE_AUTOSTART"), "1", StringComparison.Ordinal))
            AutoStartService.Apply(_settings.AutoStart);
        if (_lastSnapshot is not null)
            ApplySnapshot(_lastSnapshot);
    }

    public void SetClickThrough(bool enabled)
    {
        _settings.ClickThrough = enabled;
        ApplyClickThrough();
    }

    public void PrepareForExit()
    {
        _allowClose = true;
        if (_winEventHook != IntPtr.Zero) UnhookWinEvent(_winEventHook);
        StopSampling();
        PersistPosition();
        _monitor.Dispose();
        if (_loaded)
        {
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            _loaded = false;
        }
    }

#if DEBUG
    internal void CaptureDebugSnapshot(string path)
    {
        UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(this);
        int width = Math.Max(1, (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX));
        int height = Math.Max(1, (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY));
        var bitmap = new RenderTargetBitmap(
            width,
            height,
            96 * dpi.DpiScaleX,
            96 * dpi.DpiScaleY,
            PixelFormats.Pbgra32);
        bitmap.Render(this);

        string fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(fullPath);
        encoder.Save(stream);
    }
#endif

    private void ApplyPalette()
    {
        RootCard.Background = _palette.CardBackground;
        RootCard.BorderThickness = _palette.Transparent ? new Thickness(0) : new Thickness(1);
        RootCard.BorderBrush = _palette.Divider;
        Effect? glow = Glow;
        NetUpText.Effect = glow;
        NetDownText.Effect = glow;
        CpuPctText.Effect = glow;
        MemText.Effect = glow;
        GpuText.Effect = glow;
        CpuTempText.Effect = glow;
        NetUpUnit.Foreground = _palette.PrimaryText;
        NetDownUnit.Foreground = _palette.PrimaryText;
        ApplyAcrylic();
    }

    private void ApplyAcrylic()
    {
        // 全透明：由 WPF 分层窗口自带透明，无需亚克力。
        AcrylicHelper.Disable(this);
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            _monitor.RequestHardwareRefresh();
            PositionInTaskbar();
            if (IsVisible) _ = SampleAsync();
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        _monitor.RequestHardwareRefresh();
        Dispatcher.BeginInvoke(new Action(() =>
        {
            PositionInTaskbar();
        }), DispatcherPriority.Background);
    }

    private void Window_Closing(object sender, CancelEventArgs e)
    {
        if (_allowClose) return;
        e.Cancel = true;
        HideToTray();
    }
}
