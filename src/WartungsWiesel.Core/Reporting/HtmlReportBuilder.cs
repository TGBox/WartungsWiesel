using System.Net;
using System.Text;
using WartungsWiesel.Core.Models;

namespace WartungsWiesel.Core.Reporting;

/// <summary>
/// Builds a self-contained HTML5 diagnostic report with embedded styling and strict HTML encoding.
/// </summary>
public static class HtmlReportBuilder
{
    public static string Build(DiagnosticSnapshot snapshot, bool privacyMode)
    {
        var effective = PrivacyRedactor.Apply(snapshot, privacyMode);
        var allItems = effective.Modules.SelectMany(m => m.Items).ToList();

        int criticalCount = allItems.Count(i => i.Severity is CheckSeverity.Critical or CheckSeverity.Error);
        int warningCount = allItems.Count(i => i.Severity == CheckSeverity.Warning);
        int okCount = allItems.Count(i => i.Severity == CheckSeverity.Ok);
        int adminCount = allItems.Count(i => i.Severity == CheckSeverity.RequiresAdmin);

        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine("<html lang=\"de\">");
        sb.AppendLine("<head>");
        sb.AppendLine("  <meta charset=\"utf-8\" />");
        sb.AppendLine("  <meta name=\"viewport\" content=\"width=device-width, initial-scale=1\" />");
        sb.AppendLine("  <title>WartungsWiesel Diagnosebericht</title>");
        sb.AppendLine("  <style>");
        sb.AppendLine("    :root { --bg:#f8fafc; --card:#ffffff; --border:#e2e8f0; --text:#0f172a; --muted:#475569; --ok:#16a34a; --warn:#d97706; --crit:#dc2626; --info:#2563eb; --admin:#7c3aed; }");
        sb.AppendLine("    body { font-family:'Segoe UI',system-ui,sans-serif; background:var(--bg); color:var(--text); margin:0; padding:24px; line-height:1.45; }");
        sb.AppendLine("    .container { max-width:1120px; margin:0 auto; }");
        sb.AppendLine("    .card { background:var(--card); border:1px solid var(--border); border-radius:12px; padding:18px 20px; margin-bottom:18px; }");
        sb.AppendLine("    h1 { margin:0 0 8px 0; font-size:24px; }");
        sb.AppendLine("    h2 { margin:0 0 12px 0; font-size:18px; }");
        sb.AppendLine("    .meta { color:var(--muted); font-size:13px; display:flex; flex-wrap:wrap; gap:14px; }");
        sb.AppendLine("    .kpis { display:grid; grid-template-columns:repeat(auto-fit,minmax(160px,1fr)); gap:12px; margin-bottom:18px; }");
        sb.AppendLine("    .kpi { background:var(--card); border:1px solid var(--border); border-radius:10px; padding:14px; }");
        sb.AppendLine("    .kpi .num { font-size:24px; font-weight:700; }");
        sb.AppendLine("    .badge { display:inline-block; padding:2px 9px; border-radius:999px; font-size:12px; font-weight:600; color:#fff; white-space:nowrap; }");
        sb.AppendLine("    .b-ok { background:var(--ok); } .b-warn { background:var(--warn); } .b-crit { background:var(--crit); } .b-info { background:var(--info); } .b-admin { background:var(--admin); } .b-muted { background:#64748b; }");
        sb.AppendLine("    table { width:100%; border-collapse:collapse; font-size:13px; }");
        sb.AppendLine("    th, td { text-align:left; padding:9px 10px; border-bottom:1px solid var(--border); vertical-align:top; }");
        sb.AppendLine("    th { color:var(--muted); font-weight:600; background:#f1f5f9; }");
        sb.AppendLine("    .details-text { white-space: pre-line; }");
        sb.AppendLine("    .rec { color:#b45309; font-size:12px; margin-top:4px; }");
        sb.AppendLine("  </style>");
        sb.AppendLine("</head>");
        sb.AppendLine("<body>");
        sb.AppendLine("<div class=\"container\">");

        // Header
        sb.AppendLine("  <div class=\"card\">");
        sb.AppendLine("    <h1>WartungsWiesel – Support-Diagnosebericht</h1>");
        sb.AppendLine("    <div class=\"meta\">");
        sb.AppendLine($"      <span><strong>Zeitpunkt:</strong> {Enc(effective.CreatedAt.ToString("dd.MM.yyyy HH:mm:ss"))}</span>");
        sb.AppendLine($"      <span><strong>Rechner:</strong> {Enc(effective.MachineName)}</span>");
        sb.AppendLine($"      <span><strong>Benutzer:</strong> {Enc(effective.UserName)}</span>");
        sb.AppendLine($"      <span><strong>OS:</strong> {Enc(effective.OsDescription)}</span>");
        sb.AppendLine($"      <span><strong>Rechte:</strong> {(effective.IsElevated ? "Administrator" : "Standardbenutzer")}</span>");
        sb.AppendLine($"      <span><strong>Datenschutz-Modus:</strong> {(privacyMode ? "Aktiv" : "Aus")}</span>");
        sb.AppendLine("    </div>");
        sb.AppendLine("  </div>");

        // KPIs
        sb.AppendLine("  <div class=\"kpis\">");
        sb.AppendLine($"    <div class=\"kpi\"><div>Kritisch / Fehler</div><div class=\"num\" style=\"color:var(--crit)\">{criticalCount}</div></div>");
        sb.AppendLine($"    <div class=\"kpi\"><div>Warnungen</div><div class=\"num\" style=\"color:var(--warn)\">{warningCount}</div></div>");
        sb.AppendLine($"    <div class=\"kpi\"><div>OK</div><div class=\"num\" style=\"color:var(--ok)\">{okCount}</div></div>");
        sb.AppendLine($"    <div class=\"kpi\"><div>Admin erforderlich</div><div class=\"num\" style=\"color:var(--admin)\">{adminCount}</div></div>");
        sb.AppendLine("  </div>");

        // Categories
        foreach (var mod in effective.Modules)
        {
            sb.AppendLine("  <div class=\"card\">");
            sb.AppendLine($"    <h2>{Enc(mod.DisplayName)} <span class=\"badge {BadgeClass(mod.OverallSeverity)}\">{Enc(mod.OverallSeverity.GetDisplayLabel())}</span></h2>");
            sb.AppendLine("    <table>");
            sb.AppendLine("      <thead><tr><th>Prüfung</th><th>Status</th><th>Wert</th><th>Details &amp; Empfehlung</th></tr></thead>");
            sb.AppendLine("      <tbody>");
            foreach (var item in mod.Items)
            {
                sb.AppendLine("        <tr>");
                sb.AppendLine($"          <td><strong>{Enc(item.Title)}</strong></td>");
                sb.AppendLine($"          <td><span class=\"badge {BadgeClass(item.Severity)}\">{Enc(item.Severity.GetDisplayLabel())}</span></td>");
                sb.AppendLine($"          <td>{Enc(item.Value)}</td>");
                sb.AppendLine("          <td>");
                sb.AppendLine($"            <div class=\"details-text\">{Enc(item.Details)}</div>");
                if (!string.IsNullOrWhiteSpace(item.Recommendation))
                {
                    sb.AppendLine($"            <div class=\"rec\">Empfehlung: {Enc(item.Recommendation)}</div>");
                }
                sb.AppendLine("          </td>");
                sb.AppendLine("        </tr>");
            }
            sb.AppendLine("      </tbody>");
            sb.AppendLine("    </table>");
            sb.AppendLine("  </div>");
        }

        sb.AppendLine("</div>");
        sb.AppendLine("</body>");
        sb.AppendLine("</html>");
        return sb.ToString();
    }

    private static string Enc(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

    private static string BadgeClass(CheckSeverity severity) => severity switch
    {
        CheckSeverity.Ok => "b-ok",
        CheckSeverity.Warning => "b-warn",
        CheckSeverity.Critical or CheckSeverity.Error => "b-crit",
        CheckSeverity.RequiresAdmin => "b-admin",
        CheckSeverity.Info => "b-info",
        _ => "b-muted"
    };
}
