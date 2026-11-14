using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
#if DEBUG
using System.Windows.Media;
using System.Windows.Media.Imaging;
#endif
using SystemMonitoring.Models;
using SystemMonitoring.Services;
using WinForms = System.Windows.Forms;

namespace SystemMonitoring;

public partial class App : Application
{
    private Mutex? _mutex;
    private WinForms.NotifyIcon? _tray;
    private MainWindow? _mainWindow;
    private bool _isExiting;

    public SettingsService SettingsService { get; } = new();
    public Settings CurrentSettings { get; private set; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        AppDomain.CurrentDomain.UnhandledException += (_, args) => LogCrash(args.ExceptionObject);
        DispatcherUnhandledException += (_, args) => { LogCrash(args.Exception); args.Handled = true; };
        _mutex = new Mutex(true, @"system-monitor_SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            Shutdown();
            return;
        }

        CurrentSettings = SettingsService.Load();
        _mainWindow = new MainWindow(CurrentSettings, SettingsService);
        _mainWindow.Show();
        SetupTray();

        if (!string.Equals(
                Environment.GetEnvironmentVariable("SYSTEM_MONITOR_DISABLE_AUTOSTART"),
                "1",
                StringComparison.Ordinal))
        {
            AutoStartService.Apply(CurrentSettings.AutoStart);
        }

#if DEBUG
        ScheduleDebugCaptureIfRequested();
#endif
    }

#if DEBUG
    private void ScheduleDebugCaptureIfRequested()
    {
        string? capturePath = Environment.GetEnvironmentVariable("SYSTEM_MONITOR_CAPTURE_PATH");
        if (string.IsNullOrWhiteSpace(capturePath) || _mainWindow is null) return;

        bool captureSettings = string.Equals(
            Environment.GetEnvironmentVariable("SYSTEM_MONITOR_CAPTURE_TARGET"),
            "settings",
            StringComparison.OrdinalIgnoreCase);
        Window captureWindow = _mainWindow;
        if (captureSettings)
        {
            captureWindow = new SettingsWindow(CurrentSettings);
            captureWindow.Show();
            _mainWindow.Hide();
        }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(captureSettings ? 1 : 3) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            try
            {
                if (captureWindow is MainWindow main)
                    main.CaptureDebugSnapshot(capturePath);
                else
                    CaptureDebugWindow(captureWindow, capturePath);
            }
            finally { ExitApplication(); }
        };
        timer.Start();
    }

    private static void CaptureDebugWindow(Window window, string path)
    {
        window.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(window);
        int width = Math.Max(1, (int)Math.Ceiling(window.ActualWidth * dpi.DpiScaleX));
        int height = Math.Max(1, (int)Math.Ceiling(window.ActualHeight * dpi.DpiScaleY));
        var bitmap = new RenderTargetBitmap(
            width,
            height,
            96 * dpi.DpiScaleX,
            96 * dpi.DpiScaleY,
            PixelFormats.Pbgra32);
        bitmap.Render(window);

        string fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(fullPath);
        encoder.Save(stream);
    }
#endif

    private static void LogCrash(object? exception)
    {
        try
        {
            string path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "system-monitor", "crash.log");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} - {exception}\n\n");
        }
        catch
        {
        }
    }

    private void SetupTray()
    {
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("显示 / 隐藏", null, (_, _) => ToggleMainWindow());
        menu.Items.Add("设置", null, (_, _) => _mainWindow?.OpenSettings());

        var clickThroughItem = new WinForms.ToolStripMenuItem("点击穿透")
        {
            CheckOnClick = true,
            Checked = CurrentSettings.ClickThrough
        };
        clickThroughItem.Click += (_, _) =>
        {
            CurrentSettings.ClickThrough = clickThroughItem.Checked;
            SettingsService.Save(CurrentSettings);
            _mainWindow?.SetClickThrough(clickThroughItem.Checked);
        };
        menu.Items.Add(clickThroughItem);

        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => ExitApplication());

        _tray = new WinForms.NotifyIcon
        {
            Text = "系统监控",
            Icon = LoadIcon(),
            ContextMenuStrip = menu,
            Visible = true
        };
        _tray.MouseClick += (_, args) =>
        {
            if (args.Button == WinForms.MouseButtons.Left)
                ToggleMainWindow();
        };
    }

    private static Icon LoadIcon()
    {
        try
        {
            string? path = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(path))
                return Icon.ExtractAssociatedIcon(path) ?? SystemIcons.Application;
        }
        catch
        {
            // 使用系统默认图标。
        }
        return SystemIcons.Application;
    }

    private void ToggleMainWindow()
    {
        if (_mainWindow is null) return;
        if (_mainWindow.IsVisible)
            _mainWindow.HideToTray();
        else
            _mainWindow.ShowFromTray();
    }

    private void ExitApplication()
    {
        if (_isExiting) return;
        _isExiting = true;
        _mainWindow?.PrepareForExit();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _mainWindow?.PersistPosition();
        if (_tray is not null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
