using System.ComponentModel;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.ServiceProcess;
using WartungsWiesel.Core.Configuration;
using WartungsWiesel.Core.Models;
using WartungsWiesel.Core.Services;

namespace WartungsWiesel.Core.Diagnostics;

/// <summary>
/// Checks configured Windows services, helper processes, Registry/JSON/INI/XML configurations, and local TCP ports.
/// </summary>
public sealed class HelperAppsConfigModule : IDiagnosticModule
{
    public DiagnosticCategory Category => DiagnosticCategory.HelperAppsConfig;
    public bool HasOnDemandCheck => false;
    public string? OnDemandActionLabel => null;

    public async Task<ModuleScanResult> RunAsync(CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var items = new List<DiagnosticItem>();

        await Task.Run(() =>
        {
            foreach (var serviceRule in CompanyDiagnosticProfile.Services)
            {
                cancellationToken.ThrowIfCancellationRequested();
                items.Add(InspectService(serviceRule));
            }

            foreach (var procRule in CompanyDiagnosticProfile.Processes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                items.Add(InspectProcess(procRule));
            }

            foreach (var cfgRule in CompanyDiagnosticProfile.ConfigRules)
            {
                cancellationToken.ThrowIfCancellationRequested();
                items.Add(ConfigRuleEvaluator.Evaluate(cfgRule));
            }

            InspectPorts(items, CompanyDiagnosticProfile.Ports);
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
            CompletedAt = DateTimeOffset.Now
        };
    }

    private DiagnosticItem InspectService(ServiceCheckRule rule)
    {
        try
        {
            using var sc = new ServiceController(rule.ServiceName);
            var status = sc.Status;
            string startType = sc.StartType.ToString();

            bool running = status == ServiceControllerStatus.Running;
            var severity = running
                ? CheckSeverity.Ok
                : (rule.Required ? CheckSeverity.Critical : CheckSeverity.Warning);

            return new DiagnosticItem
            {
                Id = $"svc-{rule.ServiceName}",
                Category = Category,
                Title = $"Dienst: {rule.DisplayName}",
                Value = TranslateServiceStatus(status),
                Details = $"Dienstname: {rule.ServiceName} | Starttyp: {startType}",
                Recommendation = !running
                    ? $"Dienst '{rule.ServiceName}' ist nicht aktiv. In services.msc Starttyp und Abhängigkeiten prüfen."
                    : string.Empty,
                Severity = severity,
                JumpActionId = "services"
            };
        }
        catch (InvalidOperationException)
        {
            if (rule.IsExamplePlaceholder)
            {
                return new DiagnosticItem
                {
                    Id = $"svc-{rule.ServiceName}",
                    Category = Category,
                    Title = $"Dienst: {rule.DisplayName}",
                    Value = "Beispielregel (Dienst nicht installiert)",
                    Details = $"Dienstname: {rule.ServiceName}",
                    Recommendation = "Beispielregel in CompanyDiagnosticProfile.cs auf euren Hilfsdienst anpassen.",
                    Severity = CheckSeverity.Info
                };
            }

            return new DiagnosticItem
            {
                Id = $"svc-{rule.ServiceName}",
                Category = Category,
                Title = $"Dienst: {rule.DisplayName}",
                Value = "Dienst nicht gefunden",
                Details = $"Erwarteter Dienstname: {rule.ServiceName}",
                Recommendation = rule.Required
                    ? "Erforderlicher Dienst fehlt. Installation oder Dienstregistrierung prüfen."
                    : string.Empty,
                Severity = rule.Required ? CheckSeverity.Critical : CheckSeverity.Warning,
                JumpActionId = "services"
            };
        }
        catch (Win32Exception ex)
        {
            return new DiagnosticItem
            {
                Id = $"svc-{rule.ServiceName}",
                Category = Category,
                Title = $"Dienst: {rule.DisplayName}",
                Value = "Zugriff eingeschränkt",
                Details = ex.Message,
                Severity = CheckSeverity.RequiresAdmin,
                RequiresAdmin = true,
                JumpActionId = "services"
            };
        }
    }

    private DiagnosticItem InspectProcess(ProcessCheckRule rule)
    {
        var matches = Process.GetProcessesByName(rule.ProcessName);
        try
        {
            int count = matches.Length;
            if (count > 0)
            {
                return new DiagnosticItem
                {
                    Id = $"proc-{rule.ProcessName}",
                    Category = Category,
                    Title = $"Prozess: {rule.DisplayName}",
                    Value = $"Läuft ({count} Instanz(en))",
                    Details = $"Prozessname: {rule.ProcessName}.exe",
                    Severity = rule.Required ? CheckSeverity.Ok : CheckSeverity.Warning
                };
            }

            if (rule.IsExamplePlaceholder)
            {
                return new DiagnosticItem
                {
                    Id = $"proc-{rule.ProcessName}",
                    Category = Category,
                    Title = $"Prozess: {rule.DisplayName}",
                    Value = "Beispielregel (Prozess läuft nicht)",
                    Details = $"Prozessname: {rule.ProcessName}.exe",
                    Recommendation = "Beispielregel in CompanyDiagnosticProfile.cs auf eure Hilfsprozesse anpassen.",
                    Severity = CheckSeverity.Info
                };
            }

            return new DiagnosticItem
            {
                Id = $"proc-{rule.ProcessName}",
                Category = Category,
                Title = $"Prozess: {rule.DisplayName}",
                Value = "Läuft nicht",
                Details = $"Erwarteter Prozess: {rule.ProcessName}.exe",
                Recommendation = rule.Required
                    ? "Erforderliches Hilfsprogramm läuft nicht. Autostart bzw. manuelles Starten prüfen."
                    : string.Empty,
                Severity = rule.Required ? CheckSeverity.Critical : CheckSeverity.Ok
            };
        }
        finally
        {
            foreach (var p in matches)
                p.Dispose();
        }
    }

    private void InspectPorts(List<DiagnosticItem> items, IReadOnlyList<PortCheckRule> rules)
    {
        HashSet<int> listeningPorts;
        try
        {
            var props = IPGlobalProperties.GetIPGlobalProperties();
            listeningPorts = props.GetActiveTcpListeners().Select(ep => ep.Port).ToHashSet();
        }
        catch (Exception ex)
        {
            items.Add(new DiagnosticItem
            {
                Id = "ports-error",
                Category = Category,
                Title = "Lokale TCP-Ports",
                Value = "Nicht auslesbar",
                Details = ex.Message,
                Severity = CheckSeverity.Error
            });
            return;
        }

        foreach (var rule in rules)
        {
            bool isListening = listeningPorts.Contains(rule.Port);

            if (rule.IsExamplePlaceholder && !isListening)
            {
                items.Add(new DiagnosticItem
                {
                    Id = $"port-{rule.Port}",
                    Category = Category,
                    Title = $"Port {rule.Port}: {rule.DisplayName}",
                    Value = "Beispielregel (Port nicht belegt)",
                    Details = $"TCP-Port {rule.Port} lauscht aktuell nicht.",
                    Recommendation = "Beispielregel in CompanyDiagnosticProfile.cs auf eure verwendeten Ports anpassen.",
                    Severity = CheckSeverity.Info
                });
                continue;
            }

            bool ok = rule.ExpectListening == isListening;
            items.Add(new DiagnosticItem
            {
                Id = $"port-{rule.Port}",
                Category = Category,
                Title = $"Port {rule.Port}: {rule.DisplayName}",
                Value = isListening ? "Aktiv (Listening)" : "Frei (nicht belegt)",
                Details = rule.ExpectListening
                    ? "Erwartet: Ein lokaler Dienst sollte auf diesem Port lauschen."
                    : "Erwartet: Port sollte für eure Anwendung frei sein (Konfliktprüfung).",
                Recommendation = ok
                    ? string.Empty
                    : (rule.ExpectListening
                        ? $"Kein Dienst lauscht auf TCP-Port {rule.Port}. Zugehörigen Dienst starten."
                        : $"TCP-Port {rule.Port} wird bereits von einem anderen Prozess belegt."),
                Severity = ok ? CheckSeverity.Ok : CheckSeverity.Warning
            });
        }
    }

    private static string TranslateServiceStatus(ServiceControllerStatus status) => status switch
    {
        ServiceControllerStatus.Running => "Wird ausgeführt (Running)",
        ServiceControllerStatus.Stopped => "Beendet (Stopped)",
        ServiceControllerStatus.Paused => "Angehalten (Paused)",
        ServiceControllerStatus.StartPending => "Wird gestartet…",
        ServiceControllerStatus.StopPending => "Wird beendet…",
        _ => status.ToString()
    };
}
