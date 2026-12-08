using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using SystemMonitoring.Services;
using WinForms = System.Windows.Forms;

namespace SystemMonitoring;

public partial class MainWindow : Window
{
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
