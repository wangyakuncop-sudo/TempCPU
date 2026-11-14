using System.Windows.Media;
using Microsoft.Win32;
using SystemMonitoring.Models;

namespace SystemMonitoring.Services;

public sealed record Palette(
    SolidColorBrush CardBackground,
    SolidColorBrush PanelBackground,
    SolidColorBrush PrimaryText,
    SolidColorBrush SecondaryText,
    SolidColorBrush Accent,
    SolidColorBrush Track,
    SolidColorBrush Divider,
    bool Transparent)
{
    public static Palette FromSettings(Settings settings)
    {
        bool transparent = settings.Theme == "Transparent";
        bool light = settings.Theme switch
        {
            "Light" => true,
            "System" => IsSystemLightTheme(),
            _ => false
        };

        var accent = ParseColor(
            settings.AccentColor,
            light ? Color.FromRgb(0x00, 0x91, 0xA1) : Color.FromRgb(0x00, 0xD4, 0xE0));

        if (transparent)
        {
            // "透明"：全透明背景，仅显示文字，靠投影保证可读性。
            bool lightBackground = IsSystemLightTheme();
            if (lightBackground)
            {
                return new Palette(
                    Frozen(0x00, 0xEE, 0xEE, 0xEE),
                    Frozen(0x00, 0xEE, 0xEE, 0xEE),
                    Frozen(0xFF, 0x00, 0x00, 0x00),
                    Frozen(0xFF, 0x3C, 0x3C, 0x3C),
                    Frozen(accent),
                    Frozen(0x32, 0x00, 0x00, 0x00),
                    Frozen(0x22, 0x00, 0x00, 0x00),
                    true);
            }
            return new Palette(
                Frozen(0x00, 0x20, 0x20, 0x20),
                Frozen(0x00, 0x2A, 0x2A, 0x2A),
                Frozen(0xFF, 0xFF, 0xFF, 0xFF),
                Frozen(0xFF, 0xC9, 0xC9, 0xC9),
                Frozen(accent),
                Frozen(0x32, 0xFF, 0xFF, 0xFF),
                Frozen(0x22, 0xFF, 0xFF, 0xFF),
                true);
        }

        if (light)
        {
            return new Palette(
                Frozen(0xEF, 0xF3, 0xF6, 0xF7),
                Frozen(0xA8, 0xFF, 0xFF, 0xFF),
                Frozen(0xFF, 0x15, 0x24, 0x2C),
                Frozen(0xFF, 0x5E, 0x70, 0x78),
                Frozen(accent),
                Frozen(0x24, 0x14, 0x25, 0x2D),
                Frozen(0x1C, 0x14, 0x25, 0x2D),
                false);
        }

        return new Palette(
            Frozen(0xDB, 0x0C, 0x15, 0x1B),
            Frozen(0x72, 0x13, 0x20, 0x28),
            Frozen(0xFF, 0xF2, 0xF6, 0xF7),
            Frozen(0xFF, 0x94, 0xA4, 0xAC),
            Frozen(accent),
            Frozen(0x32, 0xFF, 0xFF, 0xFF),
            Frozen(0x22, 0xFF, 0xFF, 0xFF),
            false);
    }

    private static SolidColorBrush Frozen(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public static Color ParseColor(string hex, Color fallback)
    {
        try
        {
            if (ColorConverter.ConvertFromString(hex) is Color color)
                return color;
        }
        catch
        {
            // 使用传入的后备色。
        }

        return fallback;
    }

    private static bool IsSystemLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 1;
        }
        catch
        {
            return false;
        }
    }
}
