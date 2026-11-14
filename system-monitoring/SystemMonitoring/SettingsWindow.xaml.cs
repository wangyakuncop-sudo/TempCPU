using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SystemMonitoring.Models;

namespace SystemMonitoring;

public partial class SettingsWindow : Window
{
    private static readonly (string Name, string Hex)[] AccentPresets =
    [
        ("青蓝", "#00D4E0"),
        ("翠绿", "#2ED573"),
        ("橙黄", "#FF9F43"),
        ("紫罗兰", "#7C5CFF"),
        ("玫瑰", "#FF6B81"),
        ("正红", "#FF4757")
    ];

    private readonly Settings _settings;

    public SettingsWindow(Settings settings)
    {
        InitializeComponent();
        _settings = settings;
        CpuWarningBox.Text = settings.CpuWarningThreshold.ToString();
        CpuCriticalBox.Text = settings.CpuCriticalThreshold.ToString();
        MemoryWarningBox.Text = settings.MemoryWarningThreshold.ToString();
        MemoryCriticalBox.Text = settings.MemoryCriticalThreshold.ToString();
        AutoStartBox.IsChecked = settings.AutoStart;
        AlwaysOnTopBox.IsChecked = settings.AlwaysOnTop;
        ClickThroughBox.IsChecked = settings.ClickThrough;

        foreach (var (name, hex) in AccentPresets)
            AccentBox.Items.Add(new ComboBoxItem { Content = name, Tag = hex });
        SelectComboByTag(AccentBox, settings.AccentColor);
        SelectComboByTag(ThemeBox, settings.Theme);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!TryReadThresholdPair(CpuWarningBox.Text, CpuCriticalBox.Text, out int cpuWarning, out int cpuCritical) ||
            !TryReadThresholdPair(MemoryWarningBox.Text, MemoryCriticalBox.Text, out int memoryWarning, out int memoryCritical))
        {
            ValidationText.Text = "阈值无效：请输入 1–100，且黄色阈值必须小于红色阈值。";
            ValidationText.Foreground = new SolidColorBrush(Color.FromRgb(0xC7, 0x3E, 0x46));
            return;
        }

        _settings.CpuWarningThreshold = cpuWarning;
        _settings.CpuCriticalThreshold = cpuCritical;
        _settings.MemoryWarningThreshold = memoryWarning;
        _settings.MemoryCriticalThreshold = memoryCritical;
        _settings.AutoStart = AutoStartBox.IsChecked == true;
        _settings.AlwaysOnTop = AlwaysOnTopBox.IsChecked == true;
        _settings.ClickThrough = ClickThroughBox.IsChecked == true;
        _settings.Theme = ComboTag(ThemeBox) is { Length: > 0 } theme ? theme : "Dark";
        _settings.AccentColor = ComboTag(AccentBox) is { Length: > 0 } accent ? accent : "#00D4E0";
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    internal static bool TryReadThresholdPair(string warningText, string criticalText, out int warning, out int critical)
    {
        bool warningParsed = int.TryParse(warningText, out warning);
        bool criticalParsed = int.TryParse(criticalText, out critical);
        return warningParsed &&
               criticalParsed &&
               warning is >= 1 and <= 99 &&
               critical is >= 2 and <= 100 &&
               warning < critical;
    }

    private static void SelectComboByTag(ComboBox combo, string tag)
    {
        foreach (object value in combo.Items)
        {
            if (value is ComboBoxItem item &&
                string.Equals(item.Tag as string, tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }
        combo.SelectedIndex = 0;
    }

    private static string ComboTag(ComboBox combo)
        => (combo.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
}
