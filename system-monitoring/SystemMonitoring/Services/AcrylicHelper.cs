using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace SystemMonitoring.Services;

public static class AcrylicHelper
{
    private enum AccentState
    {
        Disabled = 0,
        Gradient = 1,
        BlurBehind = 3,
        AcrylicBlurBehind = 4
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public AccentState AccentState;
        public int AccentFlags;
        public int GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(
        IntPtr hwnd,
        ref WindowCompositionAttributeData data);

    public static void Apply(Window window, System.Windows.Media.Color tint)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        int abgr = (tint.A << 24) | (tint.B << 16) | (tint.G << 8) | tint.R;
        if (!TrySet(hwnd, AccentState.AcrylicBlurBehind, abgr) &&
            !TrySet(hwnd, AccentState.BlurBehind, abgr))
        {
            TrySet(hwnd, AccentState.Gradient, abgr);
        }
    }

    public static void Disable(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != IntPtr.Zero)
            TrySet(hwnd, AccentState.Disabled, 0);
    }

    private static bool TrySet(IntPtr hwnd, AccentState state, int gradientColor)
    {
        var policy = new AccentPolicy
        {
            AccentState = state,
            AccentFlags = 2,
            GradientColor = gradientColor
        };

        int size = Marshal.SizeOf<AccentPolicy>();
        var pointer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(policy, pointer, false);
            var data = new WindowCompositionAttributeData
            {
                Attribute = 19,
                Data = pointer,
                SizeOfData = size
            };
            return SetWindowCompositionAttribute(hwnd, ref data) != 0;
        }
        finally
        {
            Marshal.FreeHGlobal(pointer);
        }
    }
}
