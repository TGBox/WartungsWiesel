using System.Diagnostics;
using System.Management;
using Microsoft.Win32;
using WartungsWiesel.Core.Configuration;
using WartungsWiesel.Core.Models;
using WartungsWiesel.Core.Services;

namespace WartungsWiesel.Core.Diagnostics;

/// <summary>
/// Checks Windows version/build, CPU load, RAM usage, true uptime, pending reboot, and top resource processes.
/// </summary>
public sealed class SystemResourcesModule : IDiagnosticModule
{
    public DiagnosticCategory Category => DiagnosticCategory.SystemResources;
    public bool HasOnDemandCheck => false;
    public string? OnDemandActionLabel => null;

    public async Task<ModuleScanResult> RunAsync(CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var items = new List<DiagnosticItem>();
        var thresholds = CompanyDiagnosticProfile.Thresholds;

        // 1. OS Version & Build
        items.Add(InspectOsVersion());

        // 2. CPU Name & Current Utilization
        double cpuPercent = await NativeSystemMetrics.MeasureCpuUsageAsync(400, cancellationToken).ConfigureAwait(false);
        string cpuName = await Task.Run(ReadCpuName, cancellationToken).ConfigureAwait(false);
        var cpuSeverity = cpuPercent >= thresholds.CpuCriticalPercent
            ? CheckSeverity.Critical
            : cpuPercent >= thresholds.CpuWarningPercent
                ? CheckSeverity.Warning
                : CheckSeverity.Ok;

        items.Add(new DiagnosticItem
        {
            Id = "sys-cpu",
            Category = Category,
            Title = "CPU-Auslastung & Prozessor",
            Value = $"{cpuPercent:F1} % ({Environment.ProcessorCount} logische Kerne)",
            Details = cpuName,
            Recommendation = cpuSeverity >= CheckSeverity.Warning
                ? "Hohe CPU-Auslastung erkannt. Top-Prozesse unten sowie 60-Sekunden-Live-Monitor prüfen."
                : string.Empty,
            Severity = cpuSeverity
        });

        // 3. RAM Usage
        var mem = NativeSystemMetrics.GetMemoryStatus();
        var ramSeverity = mem.UsedPercent >= thresholds.RamCriticalPercent
            ? CheckSeverity.Critical
            : mem.UsedPercent >= thresholds.RamWarningPercent
                ? CheckSeverity.Warning
                : CheckSeverity.Ok;

        items.Add(new DiagnosticItem
        {
            Id = "sys-ram",
            Category = Category,
            Title = "Arbeitsspeicher (RAM)",
            Value = $"{mem.UsedPercent:F1} % belegt ({mem.UsedGb:F1} / {mem.TotalGb:F1} GB)",
            Details = $"Frei verfügbar: {mem.AvailableGb:F1} GB",
            Recommendation = ramSeverity >= CheckSeverity.Warning
                ? "Wenig freier Arbeitsspeicher. Speicherintensive Anwendungen schließen oder RAM-Bedarf prüfen."
                : string.Empty,
            Severity = ramSeverity
        });

        // 4. Real Uptime & Fast Startup detection
        items.Add(InspectUptime(thresholds));

        // 5. Pending Reboot Flags
        items.Add(InspectPendingReboot());

        // 6. Top Processes by RAM & CPU
        var (topRamItem, topCpuItem) = await InspectTopProcessesAsync(cancellationToken).ConfigureAwait(false);
        items.Add(topRamItem);
        items.Add(topCpuItem);

        sw.Stop();
        return new ModuleScanResult
        {
            Category = Category,
            DisplayName = Category.GetDisplayName(),
            Description = Category.GetDescription(),
            OverallSeverity = ModuleScanResult.ComputeOverallSeverity(items),
            Items = items,
            Duration = sw.Elapsed,
            CompletedAt = DateTimeOffset.Now
        };
    }

    private DiagnosticItem InspectOsVersion()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            string productName = key?.GetValue("ProductName")?.ToString() ?? "Windows";
            string displayVersion = key?.GetValue("DisplayVersion")?.ToString() ?? string.Empty;
            string currentBuild = key?.GetValue("CurrentBuild")?.ToString() ?? Environment.OSVersion.Version.Build.ToString();
            string ubr = key?.GetValue("UBR")?.ToString() ?? "0";

            if (int.TryParse(currentBuild, out int buildNum) && buildNum >= 22000 &&
                productName.Contains("Windows 10", StringComparison.OrdinalIgnoreCase))
            {
                productName = productName.Replace("Windows 10", "Windows 11", StringComparison.OrdinalIgnoreCase);
            }

            string arch = Environment.Is64BitOperatingSystem ? "64-Bit" : "32-Bit";
            string value = string.IsNullOrWhiteSpace(displayVersion)
                ? $"{productName} (Build {currentBuild}.{ubr})"
                : $"{productName} {displayVersion} (Build {currentBuild}.{ubr})";

            return new DiagnosticItem
            {
                Id = "sys-os",
                Category = Category,
                Title = "Betriebssystem & Build",
                Value = value,
                Details = $"Architektur: {arch} | Computername: {Environment.MachineName}",
                Severity = CheckSeverity.Ok
            };
        }
        catch (Exception ex)
        {
            return new DiagnosticItem
            {
                Id = "sys-os",
                Category = Category,
                Title = "Betriebssystem & Build",
                Value = Environment.OSVersion.VersionString,
                Details = $"Details konnten nicht vollständig gelesen werden: {ex.Message}",
                Severity = CheckSeverity.Info
            };
        }
    }

    private static string ReadCpuName()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            string? name = key?.GetValue("ProcessorNameString")?.ToString()?.Trim();
            if (!string.IsNullOrWhiteSpace(name))
                return name;
        }
        catch
        {
            // Fallback to WMI below.
        }

        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_Processor");
            foreach (var obj in searcher.Get())
            {
                return obj["Name"]?.ToString()?.Trim() ?? "Unbekannter Prozessor";
            }
        }
        catch
        {
            // Ignore WMI error.
        }

        return "Unbekannter Prozessor";
    }

    private DiagnosticItem InspectUptime(DiagnosticThresholds thresholds)
    {
        var uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
        var bootTime = DateTimeOffset.Now - uptime;

        bool fastStartupEnabled = false;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power");
            object? val = key?.GetValue("HiberbootEnabled");
            fastStartupEnabled = val is int i && i == 1;
        }
        catch
        {
            // Ignore registry read error.
        }

        var severity = uptime.TotalDays >= thresholds.UptimeCriticalDays
            ? CheckSeverity.Critical
            : uptime.TotalDays >= thresholds.UptimeWarningDays
                ? CheckSeverity.Warning
                : CheckSeverity.Ok;

        string uptimeText = $"{(int)uptime.TotalDays} T {uptime.Hours} Std. {uptime.Minutes} Min.";
        string fastStartupHint = fastStartupEnabled
            ? "Windows-Schnellstart ist aktiv – \"Herunterfahren\" setzt die echte Laufzeit nicht zurück."
            : "Windows-Schnellstart ist deaktiviert.";

        string recommendation = severity >= CheckSeverity.Warning
            ? "System wurde lange nicht vollständig neu gestartet. Bitte über Start -> Ein/Aus -> \"Neu starten\" rebooten."
            : fastStartupEnabled
                ? "Hinweis: Bei aktiviertem Schnellstart zählt nur \"Neu starten\" als echter Systemneustart."
                : string.Empty;

        return new DiagnosticItem
        {
            Id = "sys-uptime",
            Category = Category,
            Title = "Echte System-Laufzeit (Uptime)",
            Value = uptimeText,
            Details = $"Letzter echter Start: {bootTime:dd.MM.yyyy HH:mm}\n{fastStartupHint}",
            Recommendation = recommendation,
            Severity = severity
        };
    }

    private DiagnosticItem InspectPendingReboot()
    {
        var reasons = new List<string>();

        try
        {
            using var cbs = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");
            if (cbs is not null)
                reasons.Add("Component Based Servicing (CBS)");

            using var wu = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired");
            if (wu is not null)
                reasons.Add("Windows Update");

            using var sm = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager");
            if (sm?.GetValue("PendingFileRenameOperations") is string[] renames && renames.Length > 0)
                reasons.Add($"PendingFileRenameOperations ({renames.Length / 2} Einträge)");
        }
        catch
        {
            // Ignore inaccessible subkeys.
        }

        bool pending = reasons.Count > 0;
        return new DiagnosticItem
        {
            Id = "sys-pending-reboot",
            Category = Category,
            Title = "Ausstehender Systemneustart",
            Value = pending ? $"Ja ({reasons.Count} Auslöser)" : "Nein",
            Details = pending ? $"Gründe: {string.Join(", ", reasons)}" : "Keine offenen Neustart-Markierungen gefunden.",
            Recommendation = pending
                ? "Bitte einen vollständigen Neustart durchführen, bevor weitere Updates oder Installationen erfolgen."
                : string.Empty,
            Severity = pending ? CheckSeverity.Warning : CheckSeverity.Ok,
            JumpActionId = pending ? "windows-update" : null
        };
    }

    private async Task<(DiagnosticItem TopRam, DiagnosticItem TopCpu)> InspectTopProcessesAsync(CancellationToken cancellationToken)
    {
        var firstCpuSnapshot = new Dictionary<int, (string Name, TimeSpan TotalCpu, long WorkingSet)>();
        var processes = Process.GetProcesses();

        foreach (var proc in processes)
        {
            try
            {
                long ws = proc.WorkingSet64;
                TimeSpan cpu = TimeSpan.Zero;
                try
                {
                    cpu = proc.TotalProcessorTime;
                }
                catch
                {
                    // Access denied for protected system processes.
                }

                firstCpuSnapshot[proc.Id] = (proc.ProcessName, cpu, ws);
            }
            catch
            {
                // Process exited or access denied.
            }
            finally
            {
                proc.Dispose();
            }
        }

        await Task.Delay(350, cancellationToken).ConfigureAwait(false);

        var cpuDeltas = new List<(string Name, double CpuPercent)>();
        var secondProcesses = Process.GetProcesses();
        double totalWindowMs = 350.0 * Environment.ProcessorCount;

        foreach (var proc in secondProcesses)
        {
            try
            {
                if (!firstCpuSnapshot.TryGetValue(proc.Id, out var prev) || prev.TotalCpu == TimeSpan.Zero)
                    continue;

                TimeSpan nowCpu = proc.TotalProcessorTime;
                double deltaMs = (nowCpu - prev.TotalCpu).TotalMilliseconds;
                double pct = Math.Clamp(deltaMs / totalWindowMs * 100.0, 0.0, 100.0);
                if (proc.Id != 0)
                    cpuDeltas.Add((prev.Name, pct));
            }
            catch
            {
                // Protected or exited process.
            }
            finally
            {
                proc.Dispose();
            }
        }

        var topRam = firstCpuSnapshot.Values
            .OrderByDescending(p => p.WorkingSet)
            .Take(5)
            .Select(p => $"{p.Name} ({p.WorkingSet / (1024d * 1024d):F0} MB)")
            .ToList();

        var topCpu = cpuDeltas
            .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Name: g.Key, Cpu: g.Sum(i => i.CpuPercent)))
            .OrderByDescending(x => x.Cpu)
            .Take(5)
            .Select(x => $"{x.Name} ({x.Cpu:F1} %)")
            .ToList();

        var ramItem = new DiagnosticItem
        {
            Id = "sys-top-ram",
            Category = Category,
            Title = "Top-5-Prozesse nach RAM",
            Value = topRam.FirstOrDefault() ?? "Keine Daten",
            Details = topRam.Count > 0
                ? string.Join("\n", topRam.Select((entry, i) => $"{i + 1}. {entry}"))
                : "Prozessliste konnte nicht ausgelesen werden.",
            Severity = CheckSeverity.Info
        };

        var cpuItem = new DiagnosticItem
        {
            Id = "sys-top-cpu",
            Category = Category,
            Title = "Top-5-Prozesse nach CPU (Momentaufnahme)",
            Value = topCpu.FirstOrDefault() ?? "Keine messbare Last",
            Details = topCpu.Count > 0
                ? string.Join("\n", topCpu.Select((entry, i) => $"{i + 1}. {entry}"))
                : "Einige Systemprozesse erfordern Admin-Rechte für CPU-Zeiten.",
            Severity = CheckSeverity.Info
        };

        return (ramItem, cpuItem);
    }
}
