using System.Diagnostics;
using System.Net.NetworkInformation;
using WartungsWiesel.Core.Models;
using WartungsWiesel.Core.Services;

namespace WartungsWiesel.Core.Monitoring;

/// <summary>
/// Captures 1-second CPU, RAM, Disk activity, and Network throughput samples into a 60-sample ring buffer.
/// </summary>
public sealed class LiveResourceMonitor : IDisposable
{
    private readonly int _capacity;
    private readonly Queue<LiveMetricSample> _samples;
    private readonly Lock _sync = new();

    private CpuTimeSample? _prevCpu;
    private long _prevBytesReceived;
    private long _prevBytesSent;
    private DateTimeOffset _prevTimestamp;
    private PerformanceCounter? _diskCounter;
    private bool _diskCounterFailed;
    private bool _disposed;

    public LiveResourceMonitor(int capacity = 60)
    {
        _capacity = Math.Max(10, capacity);
        _samples = new Queue<LiveMetricSample>(_capacity);
    }

    public IReadOnlyList<LiveMetricSample> GetSamples()
    {
        lock (_sync)
        {
            return _samples.ToList();
        }
    }

    /// <summary>
    /// Captures one new sample, stores it in the ring buffer, and returns it.
    /// </summary>
    public LiveMetricSample CaptureNextSample()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var now = DateTimeOffset.Now;

        // CPU %
        double cpuPercent = 0;
        if (NativeSystemMetrics.TryCaptureCpuTime(out var currentCpu))
        {
            if (_prevCpu.HasValue)
            {
                cpuPercent = NativeSystemMetrics.CalculateCpuUsagePercent(_prevCpu.Value, currentCpu);
            }
            _prevCpu = currentCpu;
        }

        // Memory
        var mem = NativeSystemMetrics.GetMemoryStatus();

        // Disk % (best effort; null if Windows PerfCounter cache is corrupted)
        double? diskPercent = TryReadDiskActivityPercent();

        // Network Rx/Tx KB/s
        var (rxBytes, txBytes) = ReadTotalNetworkBytes();
        double rxKbps = 0;
        double txKbps = 0;

        if (_prevTimestamp != default)
        {
            double elapsedSec = Math.Max(0.2, (now - _prevTimestamp).TotalSeconds);
            long rxDelta = rxBytes >= _prevBytesReceived ? rxBytes - _prevBytesReceived : 0;
            long txDelta = txBytes >= _prevBytesSent ? txBytes - _prevBytesSent : 0;

            rxKbps = (rxDelta / 1024.0) / elapsedSec;
            txKbps = (txDelta / 1024.0) / elapsedSec;
        }

        _prevBytesReceived = rxBytes;
        _prevBytesSent = txBytes;
        _prevTimestamp = now;

        var sample = new LiveMetricSample
        {
            Timestamp = now,
            CpuPercent = Math.Round(cpuPercent, 1),
            MemoryPercent = Math.Round(mem.UsedPercent, 1),
            MemoryUsedGb = Math.Round(mem.UsedGb, 2),
            MemoryTotalGb = Math.Round(mem.TotalGb, 2),
            DiskActivityPercent = diskPercent.HasValue ? Math.Round(Math.Clamp(diskPercent.Value, 0.0, 100.0), 1) : null,
            NetworkRxKbps = Math.Round(rxKbps, 1),
            NetworkTxKbps = Math.Round(txKbps, 1)
        };

        lock (_sync)
        {
            if (_samples.Count >= _capacity)
                _samples.Dequeue();
            _samples.Enqueue(sample);
        }

        return sample;
    }

    private double? TryReadDiskActivityPercent()
    {
        if (_diskCounterFailed)
            return null;

        try
        {
            if (_diskCounter is null)
            {
                _diskCounter = new PerformanceCounter("PhysicalDisk", "% Disk Time", "_Total", readOnly: true);
                _ = _diskCounter.NextValue(); // First read always returns 0.
                return 0.0;
            }

            return _diskCounter.NextValue();
        }
        catch
        {
            _diskCounterFailed = true;
            _diskCounter?.Dispose();
            _diskCounter = null;
            return null;
        }
    }

    private static (long Rx, long Tx) ReadTotalNetworkBytes()
    {
        long rx = 0;
        long tx = 0;

        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up ||
                    nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    NetworkAdapterClassifier.IsFilterOrPseudoAdapter(nic.Name, nic.Description))
                {
                    continue;
                }

                var stats = nic.GetIPStatistics();
                rx += stats.BytesReceived;
                tx += stats.BytesSent;
            }
        }
        catch
        {
            // Ignore transient network interface enumeration errors.
        }

        return (rx, tx);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _diskCounter?.Dispose();
        _diskCounter = null;
    }
}
