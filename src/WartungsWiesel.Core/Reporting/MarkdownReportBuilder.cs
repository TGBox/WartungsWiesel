using System.Text;
using WartungsWiesel.Core.Models;

namespace WartungsWiesel.Core.Reporting;

/// <summary>
/// Builds a compact German Markdown summary suitable for pasting into support tickets.
/// </summary>
public static class MarkdownReportBuilder
{
    public static string Build(DiagnosticSnapshot snapshot, bool privacyMode)
    {
        var effective = PrivacyRedactor.Apply(snapshot, privacyMode);
        var sb = new StringBuilder();

        sb.AppendLine("# WartungsWiesel Diagnosebericht");
        sb.AppendLine();
        sb.AppendLine($"- **Zeitpunkt:** {effective.CreatedAt:dd.MM.yyyy HH:mm:ss}");
        sb.AppendLine($"- **Version:** {effective.AppVersion}");
        sb.AppendLine($"- **Rechner:** {effective.MachineName} | **Benutzer:** {effective.UserName}");
        sb.AppendLine($"- **Betriebssystem:** {effective.OsDescription}");
        sb.AppendLine($"- **Ausführungsrechte:** {(effective.IsElevated ? "Administrator" : "Standardbenutzer")}");
        sb.AppendLine($"- **Datenschutz-Modus:** {(privacyMode ? "Aktiv (maskiert)" : "Aus")}");
        sb.AppendLine();

        // Traffic-light summary
        sb.AppendLine("## Ampel-Übersicht");
        sb.AppendLine();
        sb.AppendLine("| Kategorie | Status | Prüfungen | Dauer |");
        sb.AppendLine("| :--- | :--- | ---: | ---: |");
        foreach (var mod in effective.Modules)
        {
            sb.AppendLine($"| {mod.DisplayName} | **{mod.OverallSeverity.GetDisplayLabel()}** | {mod.Items.Count} | {mod.Duration.TotalMilliseconds:F0} ms |");
        }
        sb.AppendLine();

        // Highlighted findings
        var findings = effective.Modules
            .SelectMany(m => m.Items)
            .Where(i => i.Severity is CheckSeverity.Critical or CheckSeverity.Error or CheckSeverity.Warning or CheckSeverity.RequiresAdmin)
            .OrderBy(i => i.Severity.GetSortPriority())
            .ToList();

        sb.AppendLine("## Auffälligkeiten & Handlungsbedarf");
        sb.AppendLine();
        if (findings.Count == 0)
        {
            sb.AppendLine("Keine kritischen Probleme oder Warnungen gefunden.");
        }
        else
        {
            foreach (var item in findings)
            {
                sb.AppendLine($"- **[{item.Severity.GetDisplayLabel()}] {item.Title}:** {item.Value}");
                if (!string.IsNullOrWhiteSpace(item.Details))
                    sb.AppendLine($"  - *Details:* {item.Details}");
                if (!string.IsNullOrWhiteSpace(item.Recommendation))
                    sb.AppendLine($"  - *Empfehlung:* {item.Recommendation}");
            }
        }
        sb.AppendLine();

        // Full module breakdown
        sb.AppendLine("## Detailergebnisse nach Kategorie");
        sb.AppendLine();
        foreach (var mod in effective.Modules)
        {
            sb.AppendLine($"### {mod.DisplayName} ({mod.OverallSeverity.GetDisplayLabel()})");
            sb.AppendLine();
            sb.AppendLine("| Prüfung | Status | Messwert | Details |");
            sb.AppendLine("| :--- | :--- | :--- | :--- |");
            foreach (var item in mod.Items)
            {
                sb.AppendLine($"| {EscapePipe(item.Title)} | {item.Severity.GetDisplayLabel()} | {EscapePipe(item.Value)} | {EscapePipe(item.Details)} |");
            }
            sb.AppendLine();
        }

        return sb.ToString();
    }

    private static string EscapePipe(string? text) =>
        string.IsNullOrEmpty(text) ? "-" : text.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
}
