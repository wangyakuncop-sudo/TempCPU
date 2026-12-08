using System.Windows;
using System.Windows.Threading;
using SystemMonitoring.Models;

namespace SystemMonitoring;

public partial class MainWindow : Window
{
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

}
