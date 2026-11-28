namespace WartungsWiesel.Core.Models;

/// <summary>
/// Single 1-second sample captured by the live resource monitor.
/// </summary>
public sealed record LiveMetricSample
{
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;
    public double CpuPercent { get; init; }
    public double MemoryPercent { get; init; }
    public double MemoryUsedGb { get; init; }
    public double MemoryTotalGb { get; init; }
    public double? DiskActivityPercent { get; init; }
    public double NetworkRxKbps { get; init; }
    public double NetworkTxKbps { get; init; }
}
