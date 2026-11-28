using System.Runtime.InteropServices;

namespace WartungsWiesel.Core.Services;

/// <summary>
/// Snapshot of physical memory capacity and usage.
/// </summary>
public readonly record struct MemoryStatusSnapshot(
    double TotalGb,
    double AvailableGb,
    double UsedGb,
    double UsedPercent);

/// <summary>
/// Snapshot of raw system CPU time counters.
/// </summary>
public readonly record struct CpuTimeSample(ulong IdleTime, ulong KernelTime, ulong UserTime);

/// <summary>
/// Display monitor geometry and effective DPI scaling information.
/// </summary>
public sealed record MonitorDisplayInfo(
    string DeviceName,
    bool IsPrimary,
    int WidthPx,
    int HeightPx,
    uint DpiX,
    uint DpiY,
    int ScalingPercent);

/// <summary>
/// Safe P/Invoke wrappers for Windows memory, CPU time, and per-monitor DPI APIs.
/// </summary>
public static class NativeSystemMetrics
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;

        public ulong ToUInt64() => ((ulong)dwHighDateTime << 32) | dwLowDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

    private const uint MonitorInfoFlagPrimary = 1;
    private const int MdtEffectiveDpi = 0;

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FILETIME lpIdleTime, out FILETIME lpKernelTime, out FILETIME lpUserTime);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX lpmi);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hMonitor, int dpiType, out uint dpiX, out uint dpiY);

    /// <summary>
    /// Reads current physical RAM metrics via GlobalMemoryStatusEx.
    /// </summary>
    public static MemoryStatusSnapshot GetMemoryStatus()
    {
        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref mem) || mem.ullTotalPhys == 0)
        {
            return new MemoryStatusSnapshot(0, 0, 0, 0);
        }

        const double bytesPerGb = 1024d * 1024d * 1024d;
        double totalGb = mem.ullTotalPhys / bytesPerGb;
        double availGb = mem.ullAvailPhys / bytesPerGb;
        double usedGb = Math.Max(0, totalGb - availGb);
        double usedPercent = mem.ullTotalPhys > 0
            ? Math.Clamp((1.0 - (double)mem.ullAvailPhys / mem.ullTotalPhys) * 100.0, 0.0, 100.0)
            : mem.dwMemoryLoad;

        return new MemoryStatusSnapshot(totalGb, availGb, usedGb, usedPercent);
    }

    /// <summary>
    /// Captures cumulative idle, kernel, and user times for delta-based CPU load calculation.
    /// </summary>
    public static bool TryCaptureCpuTime(out CpuTimeSample sample)
    {
        if (GetSystemTimes(out var idle, out var kernel, out var user))
        {
            sample = new CpuTimeSample(idle.ToUInt64(), kernel.ToUInt64(), user.ToUInt64());
            return true;
        }

        sample = default;
        return false;
    }

    /// <summary>
    /// Computes percentage CPU utilization between two <see cref="CpuTimeSample"/> snapshots.
    /// </summary>
    public static double CalculateCpuUsagePercent(CpuTimeSample previous, CpuTimeSample current)
    {
        ulong idleDelta = current.IdleTime >= previous.IdleTime ? current.IdleTime - previous.IdleTime : 0;
        ulong kernelDelta = current.KernelTime >= previous.KernelTime ? current.KernelTime - previous.KernelTime : 0;
        ulong userDelta = current.UserTime >= previous.UserTime ? current.UserTime - previous.UserTime : 0;

        // Kernel time includes idle time in Windows GetSystemTimes.
        ulong totalSystem = kernelDelta + userDelta;
        if (totalSystem == 0)
            return 0.0;

        ulong busy = totalSystem >= idleDelta ? totalSystem - idleDelta : 0;
        return Math.Clamp((double)busy / totalSystem * 100.0, 0.0, 100.0);
    }

    /// <summary>
    /// Measures CPU usage asynchronously over the requested sampling window.
    /// </summary>
    public static async Task<double> MeasureCpuUsageAsync(int sampleDelayMs = 400, CancellationToken cancellationToken = default)
    {
        if (!TryCaptureCpuTime(out var first))
            return 0.0;

        await Task.Delay(Math.Max(50, sampleDelayMs), cancellationToken).ConfigureAwait(false);

        if (!TryCaptureCpuTime(out var second))
            return 0.0;

        return CalculateCpuUsagePercent(first, second);
    }

    /// <summary>
    /// Enumerates connected monitors with pixel resolution and per-monitor DPI scaling.
    /// </summary>
    public static IReadOnlyList<MonitorDisplayInfo> GetMonitors()
    {
        var monitors = new List<MonitorDisplayInfo>();

        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMonitor, IntPtr _, ref RECT _, IntPtr _) =>
            {
                var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
                if (GetMonitorInfo(hMonitor, ref info))
                {
                    uint dpiX = 96;
                    uint dpiY = 96;
                    try
                    {
                        if (GetDpiForMonitor(hMonitor, MdtEffectiveDpi, out var dx, out var dy) == 0)
                        {
                            dpiX = dx;
                            dpiY = dy;
                        }
                    }
                    catch
                    {
                        // Fallback to 96 DPI if Shcore is unavailable.
                    }

                    int width = Math.Abs(info.rcMonitor.Right - info.rcMonitor.Left);
                    int height = Math.Abs(info.rcMonitor.Bottom - info.rcMonitor.Top);
                    bool isPrimary = (info.dwFlags & MonitorInfoFlagPrimary) != 0;
                    int scaling = (int)Math.Round(dpiX / 96.0 * 100.0);

                    monitors.Add(new MonitorDisplayInfo(
                        string.IsNullOrWhiteSpace(info.szDevice) ? $"Monitor {monitors.Count + 1}" : info.szDevice,
                        isPrimary,
                        width,
                        height,
                        dpiX,
                        dpiY,
                        scaling));
                }

                return true;
            }, IntPtr.Zero);
        }
        catch
        {
            // Ignore enumeration failure and return whatever was collected.
        }

        return monitors;
    }
}
