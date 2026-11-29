using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Management;
using System.Net.Sockets;
using Microsoft.Win32;
using WartungsWiesel.Core.Configuration;
using WartungsWiesel.Core.Models;
using WartungsWiesel.Core.Services;

namespace WartungsWiesel.Core.Diagnostics;

/// <summary>
/// Represents a single parsed event entry prior to grouping and formatting.
/// </summary>
public sealed record EventHighlightEntry(
    DateTimeOffset Timestamp,
    string Provider,
    long EventId,
    string Message,
    bool IsRelevant);

/// <summary>
/// Inspects recent Windows Event Log crashes, Antivirus/Firewall status, and NTP system clock skew.
/// </summary>
public sealed class EventLogSecurityModule : IDiagnosticModule
{
    public DiagnosticCategory Category => DiagnosticCategory.EventLogSecurity;
    public bool HasOnDemandCheck => false;
    public string? OnDemandActionLabel => null;

    public async Task<ModuleScanResult> RunAsync(CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var items = new List<DiagnosticItem>();
        var thresholds = CompanyDiagnosticProfile.Thresholds;

        await Task.Run(() =>
        {
            items.Add(InspectEventLog("Application", "Ereignisanzeige: Anwendung", thresholds, cancellationToken));
            items.Add(InspectEventLog("System", "Ereignisanzeige: System", thresholds, cancellationToken));
            items.Add(InspectSecurityLog(thresholds));
            items.Add(InspectAntivirus());
            items.Add(InspectFirewallProfiles());
        }, cancellationToken).ConfigureAwait(false);

        items.Add(await InspectSystemClockSkewAsync(thresholds, cancellationToken).ConfigureAwait(false));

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

    private DiagnosticItem InspectEventLog(
        string logName,
        string displayTitle,
        DiagnosticThresholds thresholds,
        CancellationToken cancellationToken)
    {
        try
        {
            long lookbackMs = thresholds.EventLogLookbackHours * 3600L * 1000L;
            string xpath = $"*[System[(Level=1 or Level=2) and TimeCreated[timediff(@SystemTime) <= {lookbackMs}]]]";
            var query = new EventLogQuery(logName, PathType.LogName, xpath)
            {
                ReverseDirection = true
            };

            using var reader = new EventLogReader(query);
            int totalErrors = 0;
            int relevantErrors = 0;
            var entries = new List<EventHighlightEntry>();
            const int maxEventsToScan = 250;

            while (reader.ReadEvent() is { } record)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using (record)
                {
                    totalErrors++;
                    string provider = record.ProviderName ?? "Unbekannt";
                    bool isRelevant = CompanyDiagnosticProfile.RelevantEventSources
                        .Any(s => provider.Contains(s, StringComparison.OrdinalIgnoreCase));

                    if (isRelevant)
                        relevantErrors++;

                    string msg = string.Empty;
                    try
                    {
                        msg = record.FormatDescription() ?? string.Empty;
                    }
                    catch
                    {
                        // Event provider message DLL may be missing.
                    }

                    string firstLine = msg.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? $"Event-ID {record.Id}";
                    if (firstLine.Length > 120)
                        firstLine = firstLine[..120] + "…";

                    var timestamp = record.TimeCreated.HasValue
                        ? new DateTimeOffset(record.TimeCreated.Value)
                        : DateTimeOffset.Now;

                    entries.Add(new EventHighlightEntry(timestamp, provider, record.Id, firstLine, isRelevant));

                    if (totalErrors >= maxEventsToScan)
                        break;
                }
            }

            var severity = relevantErrors > 0 && totalErrors >= thresholds.EventLogErrorWarningCount
                ? CheckSeverity.Warning
                : totalErrors >= thresholds.EventLogErrorCriticalCount
                    ? CheckSeverity.Critical
                    : totalErrors >= thresholds.EventLogErrorWarningCount
                        ? CheckSeverity.Warning
                        : CheckSeverity.Ok;

            string countLabel = totalErrors >= maxEventsToScan ? $"mind. {totalErrors}" : totalErrors.ToString();
            string formattedDetails = FormatGroupedEventHighlights(entries);
            return new DiagnosticItem
            {
                Id = $"evt-{logName.ToLowerInvariant()}",
                Category = Category,
                Title = $"{displayTitle} (letzte {thresholds.EventLogLookbackHours} Std.)",
                Value = totalErrors == 0
                    ? "0 kritische Fehler"
                    : $"{countLabel} Fehler ({relevantErrors} absturz-/datenträgerrelevant)",
                Details = string.IsNullOrEmpty(formattedDetails)
                    ? "Keine kritischen oder Fehler-Ereignisse im Zeitraum gefunden."
                    : formattedDetails,
                Recommendation = totalErrors >= thresholds.EventLogErrorWarningCount || relevantErrors > 0
                    ? "Auffällige Fehler in der Windows-Ereignisanzeige prüfen (Abstürze, .NET-Fehler oder Datenträgerwarnungen)."
                    : string.Empty,
                Severity = severity,
                JumpActionId = "event-viewer"
            };
        }
        catch (UnauthorizedAccessException)
        {
            return new DiagnosticItem
            {
                Id = $"evt-{logName.ToLowerInvariant()}",
                Category = Category,
                Title = displayTitle,
                Value = "Admin-Rechte erforderlich",
                Details = $"Das Ereignisprotokoll '{logName}' erfordert erhöhte Rechte.",
                Recommendation = "Tool über „Mit Admin-Rechten neu starten“ neu laden.",
                Severity = CheckSeverity.RequiresAdmin,
                RequiresAdmin = true,
                JumpActionId = "event-viewer"
            };
        }
        catch (Exception ex)
        {
            return new DiagnosticItem
            {
                Id = $"evt-{logName.ToLowerInvariant()}",
                Category = Category,
                Title = displayTitle,
                Value = "Nicht auslesbar",
                Details = ex.Message,
                Severity = CheckSeverity.Info,
                JumpActionId = "event-viewer"
            };
        }
    }

    private DiagnosticItem InspectSecurityLog(DiagnosticThresholds thresholds)
    {
        if (!ElevationService.IsAdministrator())
        {
            return new DiagnosticItem
            {
                Id = "evt-security",
                Category = Category,
                Title = "Ereignisanzeige: Sicherheit (Security)",
                Value = "Admin-Rechte erforderlich",
                Details = "Das Sicherheitsprotokoll kann unter Windows nur als Administrator gelesen werden.",
                Recommendation = "Für Auswertung fehlgeschlagener Anmeldungen/Audit-Ereignisse „Mit Admin-Rechten neu starten“ nutzen.",
                Severity = CheckSeverity.RequiresAdmin,
                RequiresAdmin = true,
                JumpActionId = "event-viewer"
            };
        }

        try
        {
            long lookbackMs = thresholds.EventLogLookbackHours * 3600L * 1000L;
            string xpath = $"*[System[EventID=4625 and TimeCreated[timediff(@SystemTime) <= {lookbackMs}]]]";
            var query = new EventLogQuery("Security", PathType.LogName, xpath);
            using var reader = new EventLogReader(query);
            int failedLogons = 0;
            while (reader.ReadEvent() is { } rec)
            {
                using (rec)
                {
                    failedLogons++;
                    if (failedLogons >= 100)
                        break;
                }
            }

            return new DiagnosticItem
            {
                Id = "evt-security",
                Category = Category,
                Title = $"Ereignisanzeige: Sicherheit (letzte {thresholds.EventLogLookbackHours} Std.)",
                Value = $"{failedLogons} fehlgeschlagene Anmeldungen (Event 4625)",
                Details = failedLogons > 15
                    ? "Erhöhte Anzahl fehlgeschlagener Logins erkannt."
                    : "Unauffällig.",
                Severity = failedLogons > 15 ? CheckSeverity.Warning : CheckSeverity.Ok,
                RequiresAdmin = true,
                JumpActionId = "event-viewer"
            };
        }
        catch (Exception ex)
        {
            return new DiagnosticItem
            {
                Id = "evt-security",
                Category = Category,
                Title = "Ereignisanzeige: Sicherheit (Security)",
                Value = "Auslesefehler",
                Details = ex.Message,
                Severity = CheckSeverity.Info,
                RequiresAdmin = true,
                JumpActionId = "event-viewer"
            };
        }
    }

    private DiagnosticItem InspectAntivirus()
    {
        try
        {
            var products = new List<(string Name, bool Enabled, bool UpToDate)>();
            using var searcher = new ManagementObjectSearcher(@"root\SecurityCenter2", "SELECT displayName, productState FROM AntiVirusProduct");
            foreach (var obj in searcher.Get())
            {
                string name = obj["displayName"]?.ToString() ?? "Unbekannt";
                uint state = Convert.ToUInt32(obj["productState"] ?? 0);
                // Bits 12..15 = 0x1000 (enabled), bit 4 = 0x0010 (0 means up to date).
                bool enabled = (state & 0x1000) != 0;
                bool upToDate = (state & 0x0010) == 0;
                products.Add((name, enabled, upToDate));
            }

            if (products.Count == 0)
            {
                return new DiagnosticItem
                {
                    Id = "sec-av",
                    Category = Category,
                    Title = "Antivirus-Schutz",
                    Value = "Kein registriertes Produkt gefunden",
                    Details = "SecurityCenter2 meldete keinen aktiven Virenscanner.",
                    Recommendation = "In Windows-Sicherheit prüfen, ob Microsoft Defender oder ein Firmen-AV aktiv ist.",
                    Severity = CheckSeverity.Warning,
                    JumpActionId = "security-center"
                };
            }

            bool anyEnabled = products.Any(p => p.Enabled);
            bool allUpToDate = products.Where(p => p.Enabled).All(p => p.UpToDate);
            var summary = products.Select(p =>
                $"• {p.Name}: {(p.Enabled ? "Aktiv" : "Inaktiv")}, {(p.UpToDate ? "Aktuell" : "Veraltet")}");

            var severity = !anyEnabled
                ? CheckSeverity.Critical
                : !allUpToDate
                    ? CheckSeverity.Warning
                    : CheckSeverity.Ok;

            return new DiagnosticItem
            {
                Id = "sec-av",
                Category = Category,
                Title = "Antivirus-Schutz",
                Value = anyEnabled ? string.Join(", ", products.Where(p => p.Enabled).Select(p => p.Name)) : "Deaktiviert",
                Details = string.Join("\n", summary),
                Recommendation = severity >= CheckSeverity.Warning
                    ? "Virenschutz oder Signaturen in Windows-Sicherheit prüfen. Beachte: Strenge AV-Scanner können auch App-Dateien blockieren."
                    : string.Empty,
                Severity = severity,
                JumpActionId = "security-center"
            };
        }
        catch (ManagementException)
        {
            return new DiagnosticItem
            {
                Id = "sec-av",
                Category = Category,
                Title = "Antivirus-Schutz",
                Value = "Auf Server-OS über SecurityCenter2 nicht verfügbar",
                Details = "Windows Server stellt root\\SecurityCenter2 standardmäßig nicht bereit.",
                Severity = CheckSeverity.Info,
                JumpActionId = "security-center"
            };
        }
        catch (Exception ex)
        {
            return new DiagnosticItem
            {
                Id = "sec-av",
                Category = Category,
                Title = "Antivirus-Schutz",
                Value = "Nicht ermittelbar",
                Details = ex.Message,
                Severity = CheckSeverity.Info,
                JumpActionId = "security-center"
            };
        }
    }

    private DiagnosticItem InspectFirewallProfiles()
    {
        try
        {
            var profiles = new[]
            {
                ("Domäne", @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\DomainProfile"),
                ("Privat", @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\StandardProfile"),
                ("Öffentlich", @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\PublicProfile")
            };

            var statuses = new List<string>();
            int enabledCount = 0;

            foreach (var (label, subKeyPath) in profiles)
            {
                using var key = Registry.LocalMachine.OpenSubKey(subKeyPath);
                bool enabled = key?.GetValue("EnableFirewall") is int v && v == 1;
                if (enabled)
                    enabledCount++;
                statuses.Add($"{label}: {(enabled ? "An" : "Aus")}");
            }

            return new DiagnosticItem
            {
                Id = "sec-firewall",
                Category = Category,
                Title = "Windows-Firewall-Profile",
                Value = enabledCount == 3 ? "Alle 3 Profile aktiv" : $"{enabledCount}/3 Profile aktiv",
                Details = string.Join(" | ", statuses),
                Recommendation = enabledCount == 0
                    ? "Alle Windows-Firewall-Profile sind deaktiviert (ggf. durch Drittanbieter-Firewall verwaltet)."
                    : string.Empty,
                Severity = enabledCount == 0 ? CheckSeverity.Warning : CheckSeverity.Ok,
                JumpActionId = "security-center"
            };
        }
        catch (Exception ex)
        {
            return new DiagnosticItem
            {
                Id = "sec-firewall",
                Category = Category,
                Title = "Windows-Firewall-Profile",
                Value = "Nicht auslesbar",
                Details = ex.Message,
                Severity = CheckSeverity.Info,
                JumpActionId = "security-center"
            };
        }
    }

    private async Task<DiagnosticItem> InspectSystemClockSkewAsync(DiagnosticThresholds thresholds, CancellationToken cancellationToken)
    {
        var tz = TimeZoneInfo.Local;
        DateTimeOffset? networkUtc = await TryQueryNtpUtcAsync(cancellationToken).ConfigureAwait(false);
        string source = "NTP (time.windows.com)";

        if (networkUtc is null)
        {
            networkUtc = await TryQueryHttpDateUtcAsync(cancellationToken).ConfigureAwait(false);
            source = "HTTPS-Date-Header";
        }

        if (networkUtc is null)
        {
            return new DiagnosticItem
            {
                Id = "sec-clock",
                Category = Category,
                Title = "Systemzeit & Zeitzone",
                Value = $"{DateTimeOffset.Now:dd.MM.yyyy HH:mm:ss} ({tz.DisplayName})",
                Details = "Keine Referenzzeit per NTP/HTTPS erreichbar (Offline oder UDP 123 gesperrt).",
                Severity = CheckSeverity.Info,
                JumpActionId = "date-time"
            };
        }

        double skewSeconds = Math.Abs((DateTimeOffset.UtcNow - networkUtc.Value).TotalSeconds);
        var severity = skewSeconds >= thresholds.ClockSkewCriticalSeconds
            ? CheckSeverity.Critical
            : skewSeconds >= thresholds.ClockSkewWarningSeconds
                ? CheckSeverity.Warning
                : CheckSeverity.Ok;

        return new DiagnosticItem
        {
            Id = "sec-clock",
            Category = Category,
            Title = "Systemzeit & Zeitzone",
            Value = skewSeconds < 2
                ? $"Synchron (Abweichung {skewSeconds:F1} Sek.)"
                : $"Abweichung: {skewSeconds:F1} Sek.",
            Details = $"Lokal: {DateTimeOffset.Now:dd.MM.yyyy HH:mm:ss} | Zeitzone: {tz.Id}\nReferenz: {source}",
            Recommendation = severity >= CheckSeverity.Warning
                ? "Abweichende Systemzeit kann TLS-Zertifikate, OAuth/SSO-Logins und API-Tokens ungültig machen. Zeit synchronisieren."
                : string.Empty,
            Severity = severity,
            JumpActionId = "date-time"
        };
    }

    /// <summary>
    /// Deduplicates repeated event entries and formats each distinct error group on its own bullet line.
    /// </summary>
    public static string FormatGroupedEventHighlights(IEnumerable<EventHighlightEntry> events, int maxGroups = 6)
    {
        ArgumentNullException.ThrowIfNull(events);

        var groups = events
            .GroupBy(e => (
                Provider: e.Provider.Trim().ToUpperInvariant(),
                e.EventId,
                Message: e.Message.Trim().ToUpperInvariant()))
            .Select(g =>
            {
                var latest = g.OrderByDescending(x => x.Timestamp).First();
                return (
                    Count: g.Count(),
                    Latest: latest,
                    AnyRelevant: g.Any(x => x.IsRelevant));
            })
            .OrderByDescending(x => x.AnyRelevant)
            .ThenByDescending(x => x.Latest.Timestamp)
            .Take(Math.Max(1, maxGroups))
            .ToList();

        if (groups.Count == 0)
            return string.Empty;

        var lines = groups.Select(g => g.Count > 1
            ? $"• [{g.Count}× | zuletzt {g.Latest.Timestamp:dd.MM HH:mm}] {g.Latest.Provider} (#{g.Latest.EventId}): {g.Latest.Message}"
            : $"• [{g.Latest.Timestamp:dd.MM HH:mm}] {g.Latest.Provider} (#{g.Latest.EventId}): {g.Latest.Message}");

        return string.Join("\n", lines);
    }

    private static async Task<DateTimeOffset?> TryQueryNtpUtcAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromMilliseconds(2500));

            using var udp = new UdpClient();
            var packet = new byte[48];
            packet[0] = 0x1B; // NTP client request v3

            await udp.SendAsync(packet, "time.windows.com", 123, cts.Token).ConfigureAwait(false);
            var response = await udp.ReceiveAsync(cts.Token).ConfigureAwait(false);
            if (response.Buffer.Length < 48)
                return null;

            uint intPart = ((uint)response.Buffer[40] << 24) |
                           ((uint)response.Buffer[41] << 16) |
                           ((uint)response.Buffer[42] << 8) |
                           response.Buffer[43];
            uint fracPart = ((uint)response.Buffer[44] << 24) |
                            ((uint)response.Buffer[45] << 16) |
                            ((uint)response.Buffer[46] << 8) |
                            response.Buffer[47];

            double milliseconds = (intPart * 1000.0) + (fracPart * 1000.0 / 0x100000000L);
            var ntpEpoch = new DateTimeOffset(1900, 1, 1, 0, 0, 0, TimeSpan.Zero);
            return ntpEpoch.AddMilliseconds(milliseconds);
        }
        catch
        {
            return null;
        }
    }

    private static async Task<DateTimeOffset?> TryQueryHttpDateUtcAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromMilliseconds(2500));

            using var client = new HttpClient { Timeout = TimeSpan.FromMilliseconds(2500) };
            using var req = new HttpRequestMessage(HttpMethod.Head, "https://www.microsoft.com");
            using var resp = await client.SendAsync(req, cts.Token).ConfigureAwait(false);
            return resp.Headers.Date;
        }
        catch
        {
            return null;
        }
    }
}
