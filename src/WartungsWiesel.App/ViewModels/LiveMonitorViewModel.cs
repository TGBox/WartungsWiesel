using System.Collections.ObjectModel;
using System.Windows.Threading;
using WartungsWiesel.App.Infrastructure;
using WartungsWiesel.Core.Monitoring;

namespace WartungsWiesel.App.ViewModels;

/// <summary>
/// Manages the 60-second live CPU, RAM, Disk, and Network monitor series.
/// </summary>
public sealed class LiveMonitorViewModel : ObservableObject, IDisposable
{
    private readonly LiveResourceMonitor _monitor = new(60);
    private readonly DispatcherTimer _timer;
    private bool _isPaused;
    private string _cpuText = "0,0 %";
    private string _memoryText = "0,0 %";
    private string _diskText = "Initialisiere…";
    private string _networkText = "↓ 0 KB/s | ↑ 0 KB/s";

    public LiveMonitorViewModel()
    {
        TogglePauseCommand = new RelayCommand(TogglePause);

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _timer.Tick += OnTimerTick;
        _timer.Start();
    }

    public ObservableCollection<double> CpuSeries { get; } = new();
    public ObservableCollection<double> MemorySeries { get; } = new();
    public ObservableCollection<double> DiskSeries { get; } = new();
    public ObservableCollection<double> NetworkRxSeries { get; } = new();
    public ObservableCollection<double> NetworkTxSeries { get; } = new();

    public RelayCommand TogglePauseCommand { get; }

    public bool IsPaused
    {
        get => _isPaused;
        private set
        {
            if (SetProperty(ref _isPaused, value))
                OnPropertyChanged(nameof(PauseButtonText));
        }
    }

    public string PauseButtonText => IsPaused ? "Fortsetzen" : "Pausieren";

    public string CpuText { get => _cpuText; private set => SetProperty(ref _cpuText, value); }
    public string MemoryText { get => _memoryText; private set => SetProperty(ref _memoryText, value); }
    public string DiskText { get => _diskText; private set => SetProperty(ref _diskText, value); }
    public string NetworkText { get => _networkText; private set => SetProperty(ref _networkText, value); }

    private void TogglePause() => IsPaused = !IsPaused;

    private async void OnTimerTick(object? sender, EventArgs e)
    {
        if (IsPaused)
            return;

        try
        {
            var sample = await Task.Run(() => _monitor.CaptureNextSample());

            AppendBounded(CpuSeries, sample.CpuPercent);
            AppendBounded(MemorySeries, sample.MemoryPercent);
            AppendBounded(DiskSeries, sample.DiskActivityPercent ?? 0.0);
            AppendBounded(NetworkRxSeries, sample.NetworkRxKbps);
            AppendBounded(NetworkTxSeries, sample.NetworkTxKbps);

            CpuText = $"{sample.CpuPercent:F1} %";
            MemoryText = $"{sample.MemoryPercent:F1} % ({sample.MemoryUsedGb:F1} / {sample.MemoryTotalGb:F1} GB)";
            DiskText = sample.DiskActivityPercent.HasValue
                ? $"{sample.DiskActivityPercent.Value:F1} % Aktivität"
                : "Nicht verfügbar (PerfCounter deaktiviert)";
            NetworkText = $"↓ {sample.NetworkRxKbps:F0} KB/s  |  ↑ {sample.NetworkTxKbps:F0} KB/s";
        }
        catch
        {
            // Keep UI timer resilient against transient OS counter glitches.
        }
    }

    private static void AppendBounded(ObservableCollection<double> series, double value)
    {
        if (series.Count >= 60)
            series.RemoveAt(0);
        series.Add(value);
    }

    public void Dispose()
    {
        _timer.Stop();
        _timer.Tick -= OnTimerTick;
        _monitor.Dispose();
    }
}
