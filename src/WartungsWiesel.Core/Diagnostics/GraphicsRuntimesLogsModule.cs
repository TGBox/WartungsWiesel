using System.Diagnostics;
using System.Globalization;
using System.Management;
using Microsoft.Win32;
using WartungsWiesel.Core.Configuration;
using WartungsWiesel.Core.Models;
using WartungsWiesel.Core.Services;

namespace WartungsWiesel.Core.Diagnostics;

/// <summary>
/// Inspects monitors and DPI scaling, GPU drivers, installed runtimes, and collects application log previews.
/// </summary>
public sealed class GraphicsRuntimesLogsModule : IDiagnosticModule
{
    public DiagnosticCategory Category => DiagnosticCategory.GraphicsRuntimesLogs;
    public bool HasOnDemandCheck => false;
    public string? OnDemandActionLabel => null;

    public async Task<ModuleScanResult> RunAsync(CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var items = new List<DiagnosticItem>();
        IReadOnlyList<CollectedLogSummary> logs = Array.Empty<CollectedLogSummary>();

        await Task.Run(() =>
        {
            items.Add(InspectDisplaysAndDpi());
            cancellationToken.ThrowIfCancellationRequested();
            items.AddRange(InspectGpuDrivers());
            cancellationToken.ThrowIfCancellationRequested();
            items.Add(InspectDotNetDesktopRuntime());
            items.Add(InspectDotNetFramework());
            items.Add(InspectVcRedistributables());
            items.Add(InspectWebView2Runtime());
            cancellationToken.ThrowIfCancellationRequested();

            logs = LogCollectorService.Collect(CompanyDiagnosticProfile.LogSources);
            items.Add(BuildLogsSummaryItem(logs));
        }, cancellationToken).ConfigureAwait(false);

        sw.Stop();
        return new ModuleScanResult
        {
            Category = Category,
            DisplayName = Category.GetDisplayName(),
            Description = Category.GetDescription(),
            OverallSeverity = ModuleScanResult.ComputeOverallSeverity(items),
            Items = items,
            Duration = sw.Elapsed,
            CompletedAt = DateTimeOffset.Now,
            CollectedLogs = logs
        };
    }

    private DiagnosticItem InspectDisplaysAndDpi()
    {
        var monitors = NativeSystemMetrics.GetMonitors();
        if (monitors.Count == 0)
        {
            return new DiagnosticItem
            {
                Id = "gfx-monitors",
                Category = Category,
                Title = "Monitore & DPI-Skalierung",
                Value = "Keine Anzeigedaten",
                Severity = CheckSeverity.Info,
                JumpActionId = "display-settings"
            };
        }

        bool mixedDpi = monitors.Select(m => m.ScalingPercent).Distinct().Count() > 1;
        bool highDpi = monitors.Any(m => m.ScalingPercent > 125);

        var descriptions = monitors.Select((m, idx) =>
            $"• Monitor #{idx + 1}{(m.IsPrimary ? " (Primär)" : string.Empty)}: {m.WidthPx}×{m.HeightPx} px @ {m.ScalingPercent} %");

        var severity = mixedDpi || highDpi ? CheckSeverity.Info : CheckSeverity.Ok;
        string recommendation = mixedDpi
            ? "Unterschiedliche DPI-Skalierungen auf mehreren Monitoren erkannt – kann bei älteren UI-Fenstern zu Unschärfe oder Versatz führen."
            : highDpi
                ? "Hohe DPI-Skalierung (>125 %) aktiv – hilfreich als Hinweis bei abgeschnittenen UI-Elementen."
                : string.Empty;

        return new DiagnosticItem
        {
            Id = "gfx-monitors",
            Category = Category,
            Title = "Monitore & DPI-Skalierung",
            Value = $"{monitors.Count} Monitor(e) ({string.Join(", ", monitors.Select(m => $"{m.ScalingPercent}%"))})",
            Details = string.Join("\n", descriptions),
            Recommendation = recommendation,
            Severity = severity,
            JumpActionId = "display-settings"
        };
    }

    private IEnumerable<DiagnosticItem> InspectGpuDrivers()
    {
        var thresholds = CompanyDiagnosticProfile.Thresholds;
        var results = new List<DiagnosticItem>();

        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, DriverVersion, DriverDate FROM Win32_VideoController");
            int idx = 0;
            foreach (var obj in searcher.Get())
            {
                idx++;
                string name = obj["Name"]?.ToString() ?? $"Grafikkarte #{idx}";
                string version = obj["DriverVersion"]?.ToString() ?? "Unbekannt";
                string? rawDate = obj["DriverDate"]?.ToString();

                DateTime? driverDate = ParseWmiDate(rawDate);
                int? ageDays = driverDate.HasValue ? Math.Max(0, (int)(DateTime.Now - driverDate.Value).TotalDays) : null;

                var severity = CheckSeverity.Ok;
                if (ageDays >= thresholds.GpuDriverAgeCriticalDays)
                    severity = CheckSeverity.Warning;
                else if (ageDays >= thresholds.GpuDriverAgeWarningDays)
                    severity = CheckSeverity.Info;

                string dateText = driverDate.HasValue ? $"{driverDate:dd.MM.yyyy} (vor {ageDays} Tagen)" : "Datum unbekannt";
                results.Add(new DiagnosticItem
                {
                    Id = $"gfx-gpu-{idx}",
                    Category = Category,
                    Title = $"Grafikkarte: {name}",
                    Value = $"Treiber {version} ({dateText})",
                    Details = $"WMI Win32_VideoController #{idx}",
                    Recommendation = ageDays >= thresholds.GpuDriverAgeCriticalDays
                        ? "Grafiktreiber ist über 2 Jahre alt. Bei Grafik-, Darstellungs- oder Absturzproblemen Treiber aktualisieren."
                        : string.Empty,
                    Severity = severity,
                    JumpActionId = "device-manager"
                });
            }
        }
        catch (Exception ex)
        {
            results.Add(new DiagnosticItem
            {
                Id = "gfx-gpu-err",
                Category = Category,
                Title = "Grafikkarte & Treiber",
                Value = "Abfrage fehlgeschlagen",
                Details = ex.Message,
                Severity = CheckSeverity.Info,
                JumpActionId = "device-manager"
            });
        }

        if (results.Count == 0)
        {
            results.Add(new DiagnosticItem
            {
                Id = "gfx-gpu-none",
                Category = Category,
                Title = "Grafikkarte & Treiber",
                Value = "Keine GPU über WMI gemeldet",
                Severity = CheckSeverity.Info,
                JumpActionId = "device-manager"
            });
        }

        return results;
    }

    private DiagnosticItem InspectDotNetDesktopRuntime()
    {
        var versions = new List<string>();
        try
        {
            string baseDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "dotnet", "shared", "Microsoft.WindowsDesktop.App");

            if (Directory.Exists(baseDir))
            {
                versions.AddRange(Directory.GetDirectories(baseDir)
                    .Select(Path.GetFileName)
                    .Where(v => !string.IsNullOrWhiteSpace(v))!
                    .OrderByDescending(v => v)!);
            }
        }
        catch
        {
            // Ignore.
        }

        return new DiagnosticItem
        {
            Id = "rt-dotnet-desktop",
            Category = Category,
            Title = ".NET Desktop Runtimes",
            Value = versions.Count > 0 ? $"{versions.Count} Version(en) installiert (neueste: {versions[0]})" : "Keine Desktop-Runtimes gefunden",
            Details = versions.Count > 0 ? string.Join(", ", versions.Take(8)) : "Pfad C:\\Program Files\\dotnet\\shared\\Microsoft.WindowsDesktop.App nicht gefunden.",
            Severity = versions.Count > 0 ? CheckSeverity.Ok : CheckSeverity.Info
        };
    }

    private DiagnosticItem InspectDotNetFramework()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full");
            object? releaseObj = key?.GetValue("Release");
            string? version = key?.GetValue("Version")?.ToString();

            if (releaseObj is int release)
            {
                string friendly = release switch
                {
                    >= 533320 => "4.8.1 oder neuer",
                    >= 528040 => "4.8",
                    >= 461808 => "4.7.2",
                    >= 461308 => "4.7.1",
                    >= 460798 => "4.7",
                    >= 394802 => "4.6.2",
                    _ => $"Release {release}"
                };

                return new DiagnosticItem
                {
                    Id = "rt-netfx4",
                    Category = Category,
                    Title = ".NET Framework 4.x",
                    Value = friendly,
                    Details = $"Version: {version ?? "-"} | Release-Key: {release}",
                    Severity = release >= 528040 ? CheckSeverity.Ok : CheckSeverity.Warning
                };
            }
        }
        catch
        {
            // Ignore.
        }

        return new DiagnosticItem
        {
            Id = "rt-netfx4",
            Category = Category,
            Title = ".NET Framework 4.x",
            Value = "Nicht erkannt",
            Severity = CheckSeverity.Info
        };
    }

    private DiagnosticItem InspectVcRedistributables()
    {
        var found = new List<string>();
        var uninstallRoots = new[]
        {
            (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall")
        };

        foreach (var (hive, path) in uninstallRoots)
        {
            try
            {
                using var root = hive.OpenSubKey(path);
                if (root is null)
                    continue;

                foreach (string subName in root.GetSubKeyNames())
                {
                    using var sub = root.OpenSubKey(subName);
                    string? name = sub?.GetValue("DisplayName")?.ToString();
                    if (!string.IsNullOrWhiteSpace(name) &&
                        name.Contains("Visual C++", StringComparison.OrdinalIgnoreCase) &&
                        name.Contains("Redistributable", StringComparison.OrdinalIgnoreCase))
                    {
                        found.Add(name);
                    }
                }
            }
            catch
            {
                // Ignore inaccessible registry entries.
            }
        }

        var distinct = found.Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(x => x).ToList();
        string details;
        if (distinct.Count == 0)
        {
            details = "Kein Eintrag unter Uninstall gefunden.";
        }
        else
        {
            var lines = distinct.Take(8).Select(pkg => $"• {pkg}").ToList();
            if (distinct.Count > 8)
                lines.Add($"• … sowie {distinct.Count - 8} weitere Pakete");
            details = string.Join("\n", lines);
        }

        return new DiagnosticItem
        {
            Id = "rt-vcredist",
            Category = Category,
            Title = "Visual C++ Redistributables",
            Value = distinct.Count > 0 ? $"{distinct.Count} Paket(e) installiert" : "Keine VC++ Redistributables gefunden",
            Details = details,
            Severity = distinct.Count > 0 ? CheckSeverity.Ok : CheckSeverity.Info
        };
    }

    private DiagnosticItem InspectWebView2Runtime()
    {
        string? version = null;
        var paths = new[]
        {
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}"),
            (Registry.LocalMachine, @"SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}"),
            (Registry.CurrentUser, @"Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}")
        };

        foreach (var (hive, path) in paths)
        {
            try
            {
                using var key = hive.OpenSubKey(path);
                string? pv = key?.GetValue("pv")?.ToString();
                if (!string.IsNullOrWhiteSpace(pv) && pv != "0.0.0.0")
                {
                    version = pv;
                    break;
                }
            }
            catch
            {
                // Ignore.
            }
        }

        return new DiagnosticItem
        {
            Id = "rt-webview2",
            Category = Category,
            Title = "Microsoft Edge WebView2 Runtime",
            Value = version is not null ? $"Installiert ({version})" : "Nicht gefunden",
            Details = version is not null
                ? "Evergreen WebView2 Runtime ist vorhanden."
                : "WebView2 Runtime wird von vielen modernen Windows- und Desktop-Apps benötigt.",
            Severity = version is not null ? CheckSeverity.Ok : CheckSeverity.Info
        };
    }

    private DiagnosticItem BuildLogsSummaryItem(IReadOnlyList<CollectedLogSummary> logs)
    {
        int totalErrors = logs.Sum(l => l.ErrorLineCount);
        var severity = totalErrors > 0 ? CheckSeverity.Warning : CheckSeverity.Info;

        return new DiagnosticItem
        {
            Id = "logs-summary",
            Category = Category,
            Title = "Eingesammelte Anwendungs-Logs",
            Value = logs.Count == 0
                ? "Keine Logdateien in konfigurierten Pfaden gefunden"
                : $"{logs.Count} Logdatei(en), {totalErrors} Fehlerzeile(n)",
            Details = logs.Count == 0
                ? "Hinweis: Firmen-Logpfade können in CompanyDiagnosticProfile.cs (LogSources) angepasst werden."
                : string.Join("\n", logs.Select(l => $"• {Path.GetFileName(l.FilePath)} ({l.ErrorLineCount} Fehler, {l.FileSizeBytes / 1024d:F0} KB)")),
            Recommendation = totalErrors > 0
                ? "Log-Vorschau unten prüfen oder vollständiges Diagnose-ZIP für 2nd-Level-Support exportieren."
                : string.Empty,
            Severity = severity
        };
    }

    private static DateTime? ParseWmiDate(string? wmiDate)
    {
        if (string.IsNullOrWhiteSpace(wmiDate) || wmiDate.Length < 8)
            return null;

        if (DateTime.TryParseExact(wmiDate[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            return dt;

        return null;
    }
}
