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

    private void Window_SourceInitialized(object sender, EventArgs e)
    {
        ApplyAcrylic();
        ApplyClickThrough();
        var hwnd = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
        _winEventDelegate = OnForegroundChanged;
        _winEventHook = SetWinEventHook(0x0003, 0x0003, IntPtr.Zero, _winEventDelegate, 0, 0, 0);
        ExcludeFromMinimizeAll();
        ApplyWindowMode();
    }

    private void Window_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!_loaded) return;
        if (IsVisible)
            StartSampling();
        else
            StopSampling();
    }

    private void StartSampling()
    {
        if (!IsVisible || _timer.IsEnabled) return;
        _timer.Start();
    }

    private void StopSampling() => _timer.Stop();

    private async Task SampleAsync()
    {
        if (!IsVisible || _sampleInProgress || _allowClose) return;
        _sampleInProgress = true;
        try
        {
            var snapshot = await Task.Run(_monitor.Sample);
            if (!IsVisible || _allowClose) return;
            _lastSnapshot = snapshot;
            ApplySnapshot(snapshot);
        }
        catch
        {
            // 单次采集失败时保留上一次画面，下一秒自动重试。
        }
        finally
        {
            _sampleInProgress = false;
        }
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

    // ---------- Shell 桌面、点击穿透与窗口层级 ----------

    private const int WmSysCommand = 0x0112;
    private const int ScMinimize = 0xF020;
    private const int WmWindowPosChanging = 0x0046;
    private const int WmDeviceChange = 0x0219;
    private const int DbtDeviceArrival = 0x8000;
    private const int DbtDeviceRemoveComplete = 0x8004;
    private const int DbtDevNodesChanged = 0x0007;
    private const int GwlStyle = -16;
    private const int GwlpHwndParent = -8;
    private const int WsMinimizeBox = 0x00020000;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpHideWindow = 0x0080;

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPositionNative
    {
        public IntPtr Hwnd;
        public IntPtr HwndInsertAfter;
        public int X;
        public int Y;
        public int Width;
        public int Height;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RectNative
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private IntPtr WndProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmWindowPosChanging)
        {
            var position = Marshal.PtrToStructure<WindowPositionNative>(lParam);
            if (position.X <= -32000 || position.Y <= -32000 || (position.Flags & SwpHideWindow) != 0)
            {
                position.Flags |= SwpNoMove | SwpNoSize | SwpNoZOrder;
                Marshal.StructureToPtr(position, lParam, false);
                handled = true;
            }
        }
        else if (message == WmSysCommand && (wParam.ToInt32() & 0xFFF0) == ScMinimize)
        {
            handled = true;
        }
        else if (message == WmDeviceChange &&
                 wParam.ToInt32() is DbtDeviceArrival or DbtDeviceRemoveComplete or DbtDevNodesChanged)
        {
            _monitor.RequestHardwareRefresh();
        }
        return IntPtr.Zero;
    }

    private void Window_StateChanged(object sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
    }

    private void AttachToShellDesktop()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var shell = GetShellWindow();
        if (hwnd != IntPtr.Zero && shell != IntPtr.Zero)
            SetWindowOwner(hwnd, shell);
    }

    private void ExcludeFromMinimizeAll()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        int style = GetWindowLong(hwnd, GwlStyle);
        if ((style & WsMinimizeBox) != 0)
            SetWindowLong(hwnd, GwlStyle, style & ~WsMinimizeBox);
    }

    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x00000020;
    private const int WsExLayered = 0x00080000;
    private const int WsExNoActivate = 0x08000000;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoActivate = 0x0010;

    private void ApplyClickThrough()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        int extendedStyle = GetWindowLong(hwnd, GwlExStyle);
        if (_settings.ClickThrough)
            extendedStyle |= WsExTransparent | WsExLayered | WsExNoActivate;
        else
            extendedStyle &= ~(WsExTransparent | WsExNoActivate);
        SetWindowLong(hwnd, GwlExStyle, extendedStyle);
    }

    private void ApplyWindowMode()
    {
        Topmost = true;
    }

    // ---------- 固定定位：嵌入任务栏 ----------

    private void OnForegroundChanged(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (IsVisible)
            Dispatcher.BeginInvoke(EnsureTopmost, DispatcherPriority.Background);
    }

    private void EnsureTopmost()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    private void PositionInTaskbar()
    {
        if (TryGetWindowPixelRect(out var window))
        {
            var screen = WinForms.Screen.FromRectangle(new System.Drawing.Rectangle(
                window.Left,
                window.Top,
                window.Width,
                window.Height));
            var work = ToPixelRect(screen.WorkingArea);
            int taskbarHeight = screen.Bounds.Bottom - work.Bottom;
            int targetY = work.Bottom + Math.Max(0, (taskbarHeight - window.Height) / 2);
            MoveWindowPixels(new PixelPoint(work.Left + 4, targetY));
            return;
        }

        var workArea = SystemParameters.WorkArea;
        Left = workArea.Left + 4;
        Top = workArea.Bottom;
    }

    private bool TryGetWindowPixelRect(out PixelRect rectangle)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero && GetWindowRect(hwnd, out var native) &&
            native.Right > native.Left && native.Bottom > native.Top)
        {
            rectangle = new PixelRect(native.Left, native.Top, native.Right, native.Bottom);
            return true;
        }
        rectangle = default;
        return false;
    }

    private static PixelRect ToPixelRect(System.Drawing.Rectangle rectangle)
        => new(rectangle.Left, rectangle.Top, rectangle.Right, rectangle.Bottom);

    private void MoveWindowPixels(PixelPoint target)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
            SetWindowPos(hwnd, IntPtr.Zero, target.X, target.Y, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
    }

    public void PersistPosition(bool userMoved = false)
    {
        // 组件固定于屏幕左下角，不再记忆窗口位置。
    }

    private delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr window, int index);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr window, int index, int newLong);

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr window, int index, IntPtr newLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr32(IntPtr window, int index, IntPtr newLong);

    private static void SetWindowOwner(IntPtr window, IntPtr owner)
    {
        if (IntPtr.Size == 8) SetWindowLongPtr64(window, GwlpHwndParent, owner);
        else SetWindowLongPtr32(window, GwlpHwndParent, owner);
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr window,
        IntPtr insertAfter,
        int x,
        int y,
        int width,
        int height,
        uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr window, out RectNative rectangle);
}
