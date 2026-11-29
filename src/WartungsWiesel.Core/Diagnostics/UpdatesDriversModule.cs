using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using WartungsWiesel.Core.Configuration;
using WartungsWiesel.Core.Models;

namespace WartungsWiesel.Core.Diagnostics;

/// <summary>
/// Checks local Windows Update history, offline update cache, optional online update search, and Device Manager errors.
/// </summary>
public sealed class UpdatesDriversModule : IDiagnosticModule
{
    public DiagnosticCategory Category => DiagnosticCategory.UpdatesDrivers;
    public bool HasOnDemandCheck => true;
    public string? OnDemandActionLabel => "Online nach Windows-Updates suchen";

    public Task<ModuleScanResult> RunAsync(CancellationToken cancellationToken = default) =>
        ExecuteInternalAsync(onlineUpdateSearch: false, cancellationToken);

    public Task<ModuleScanResult> RunOnDemandAsync(CancellationToken cancellationToken = default) =>
        ExecuteInternalAsync(onlineUpdateSearch: true, cancellationToken);

    private async Task<ModuleScanResult> ExecuteInternalAsync(bool onlineUpdateSearch, CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        var items = new List<DiagnosticItem>();

        await Task.Run(() =>
        {
            items.Add(InspectLastUpdateDate());
            cancellationToken.ThrowIfCancellationRequested();
            items.Add(InspectWindowsUpdateAgent(onlineUpdateSearch));
            cancellationToken.ThrowIfCancellationRequested();
            items.AddRange(InspectFaultyDevices());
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
            HasOnDemandCheck = HasOnDemandCheck,
            OnDemandActionLabel = OnDemandActionLabel
        };
    }

    private DiagnosticItem InspectLastUpdateDate()
    {
        var thresholds = CompanyDiagnosticProfile.Thresholds;
        DateTime? latestDate = null;
        string? latestKb = null;

        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT HotFixID, InstalledOn FROM Win32_QuickFixEngineering");
            foreach (var obj in searcher.Get())
            {
                string? rawDate = obj["InstalledOn"]?.ToString();
                if (DateTime.TryParse(rawDate, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var parsed) ||
                    DateTime.TryParse(rawDate, CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out parsed))
                {
                    if (latestDate is null || parsed > latestDate)
                    {
                        latestDate = parsed;
                        latestKb = obj["HotFixID"]?.ToString();
                    }
                }
            }
        }
        catch
        {
            // Fallback to Registry below.
        }

        if (latestDate is null)
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\Results\Install");
                if (DateTime.TryParse(key?.GetValue("LastSuccessTime")?.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var regDate))
                {
                    latestDate = regDate.ToLocalTime();
                }
            }
            catch
            {
                // Ignore.
            }
        }

        if (latestDate is null)
        {
            return new DiagnosticItem
            {
                Id = "upd-last-install",
                Category = Category,
                Title = "Letztes installiertes Windows-Update",
                Value = "Datum nicht ermittelbar",
                Details = "Weder Hotfix-Liste noch Update-Registry lieferten ein Installationsdatum.",
                Severity = CheckSeverity.Info,
                JumpActionId = "windows-update"
            };
        }

        int ageDays = Math.Max(0, (int)(DateTime.Now - latestDate.Value).TotalDays);
        var severity = ageDays >= thresholds.UpdateAgeCriticalDays
            ? CheckSeverity.Critical
            : ageDays >= thresholds.UpdateAgeWarningDays
                ? CheckSeverity.Warning
                : CheckSeverity.Ok;

        return new DiagnosticItem
        {
            Id = "upd-last-install",
            Category = Category,
            Title = "Letztes installiertes Windows-Update",
            Value = $"{latestDate:dd.MM.yyyy} (vor {ageDays} Tagen)",
            Details = string.IsNullOrWhiteSpace(latestKb)
                ? "Quelle: Windows Update Installationsverlauf"
                : $"Letzter Hotfix: {latestKb}",
            Recommendation = severity >= CheckSeverity.Warning
                ? "System wurde länger nicht aktualisiert. Windows Update prüfen."
                : string.Empty,
            Severity = severity,
            JumpActionId = "windows-update"
        };
    }

    private DiagnosticItem InspectWindowsUpdateAgent(bool onlineSearch)
    {
        try
        {
            Type? sessionType = Type.GetTypeFromProgID("Microsoft.Update.Session");
            if (sessionType is null)
            {
                return new DiagnosticItem
                {
                    Id = "upd-wua",
                    Category = Category,
                    Title = "Ausstehende Windows-Updates",
                    Value = "Windows Update Agent nicht verfügbar",
                    Severity = CheckSeverity.Info,
                    JumpActionId = "windows-update"
                };
            }

            dynamic session = Activator.CreateInstance(sessionType)!;
            dynamic searcher = session.CreateUpdateSearcher();
            searcher.Online = onlineSearch;

            dynamic result = searcher.Search("IsInstalled=0 and Type='Software' and IsHidden=0");
            int count = (int)result.Updates.Count;

            var titles = new List<string>();
            for (int i = 0; i < Math.Min(count, 5); i++)
            {
                string title = (string)result.Updates.Item(i).Title;
                titles.Add($"• {title}");
            }
            if (count > 5)
            {
                titles.Add($"• … sowie {count - 5} weitere Update(s)");
            }

            string modeLabel = onlineSearch ? "Online-Suche" : "Lokaler Update-Cache";
            var severity = count > 0 ? CheckSeverity.Warning : CheckSeverity.Ok;

            return new DiagnosticItem
            {
                Id = "upd-wua",
                Category = Category,
                Title = $"Ausstehende Windows-Updates ({modeLabel})",
                Value = count == 0 ? "Keine ausstehenden Updates gefunden" : $"{count} Update(s) ausstehend",
                Details = count == 0
                    ? (onlineSearch
                        ? "Online-Abfrage gegen Windows Update ergab keine offenen Software-Updates."
                        : "Hinweis: Im Offline-Cache werden ggf. noch nicht synchronisierte Updates nicht angezeigt. Für Live-Prüfung „Online nach Windows-Updates suchen“ nutzen.")
                    : string.Join("\n", titles),
                Recommendation = count > 0
                    ? "Ausstehende Windows-Updates installieren und anschließend neu starten."
                    : string.Empty,
                Severity = severity,
                JumpActionId = "windows-update"
            };
        }
        catch (COMException ex)
        {
            return new DiagnosticItem
            {
                Id = "upd-wua",
                Category = Category,
                Title = "Ausstehende Windows-Updates",
                Value = onlineUpdateMsg(onlineSearch),
                Details = $"WUA-COM-Abfrage nicht möglich (HRESULT 0x{ex.ErrorCode:X8}): {ex.Message}",
                Recommendation = "Update-Status direkt in den Windows-Einstellungen prüfen.",
                Severity = CheckSeverity.Info,
                JumpActionId = "windows-update"
            };
        }
        catch (Exception ex)
        {
            return new DiagnosticItem
            {
                Id = "upd-wua",
                Category = Category,
                Title = "Ausstehende Windows-Updates",
                Value = "Prüfung eingeschränkt",
                Details = ex.Message,
                Severity = CheckSeverity.Info,
                JumpActionId = "windows-update"
            };
        }

        static string onlineUpdateMsg(bool online) =>
            online ? "Online-Update-Suche fehlgeschlagen" : "Offline-Cache nicht verfügbar";
    }

    private IReadOnlyList<DiagnosticItem> InspectFaultyDevices()
    {
        var results = new List<DiagnosticItem>();
        var faulty = new List<(string Name, uint Code, string DeviceId)>();

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, ConfigManagerErrorCode, DeviceID FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0");

            foreach (var obj in searcher.Get())
            {
                string name = obj["Name"]?.ToString() ?? "Unbekanntes Gerät";
                uint code = Convert.ToUInt32(obj["ConfigManagerErrorCode"] ?? 0);
                string devId = obj["DeviceID"]?.ToString() ?? string.Empty;
                faulty.Add((name, code, devId));
            }
        }
        catch (Exception ex)
        {
            results.Add(new DiagnosticItem
            {
                Id = "drv-pnp",
                Category = Category,
                Title = "Geräte-Manager & Treiberstatus",
                Value = "Abfrage fehlgeschlagen",
                Details = ex.Message,
                Severity = CheckSeverity.Error,
                JumpActionId = "device-manager"
            });
            return results;
        }

        if (faulty.Count == 0)
        {
            results.Add(new DiagnosticItem
            {
                Id = "drv-pnp-ok",
                Category = Category,
                Title = "Geräte-Manager & Treiberstatus",
                Value = "Alle Geräte fehlerfrei (0 Fehler)",
                Details = "Keine fehlenden oder fehlerhaften Gerätetreiber erkannt.",
                Severity = CheckSeverity.Ok,
                JumpActionId = "device-manager"
            });
            return results;
        }

        // Ignore code 22 (manually disabled) as Info; missing/broken drivers as Critical/Warning
        foreach (var (name, code, devId) in faulty.Take(10))
        {
            var severity = code == 22 ? CheckSeverity.Info : CheckSeverity.Warning;
            if (code is 1 or 10 or 28 or 31 or 43)
                severity = CheckSeverity.Critical;

            results.Add(new DiagnosticItem
            {
                Id = $"drv-{devId.GetHashCode():X}",
                Category = Category,
                Title = $"Gerätefehler: {name}",
                Value = $"Fehlercode {code}: {DescribeConfigManagerCode(code)}",
                Details = $"Geräte-ID: {devId}",
                Recommendation = code == 22
                    ? "Gerät ist deaktiviert – bei Bedarf im Geräte-Manager wieder aktivieren."
                    : "Treiber im Geräte-Manager prüfen, aktualisieren oder neu installieren.",
                Severity = severity,
                JumpActionId = "device-manager"
            });
        }

        return results;
    }

    private static string DescribeConfigManagerCode(uint code) => code switch
    {
        1 => "Gerät ist nicht richtig konfiguriert",
        10 => "Gerät kann nicht gestartet werden",
        12 => "Nicht genügend freie Ressourcen",
        14 => "Neustart erforderlich",
        18 => "Treiber für dieses Gerät neu installieren",
        22 => "Gerät ist deaktiviert",
        24 => "Gerät ist nicht vorhanden oder funktioniert nicht",
        28 => "Treiber für dieses Gerät sind nicht installiert",
        31 => "Gerät funktioniert nicht ordnungsgemäß (Treiberfehler)",
        43 => "Gerät wurde aufgrund eines Fehlers angehalten",
        45 => "Hardwaregerät derzeit nicht am Computer angeschlossen",
        _ => "Unbekannter Geräte-Manager-Status"
    };
}
