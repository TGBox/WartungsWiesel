namespace WartungsWiesel.Core.Models;

/// <summary>
/// Defines the seven core diagnostic modules in WartungsWiesel.
/// </summary>
public enum DiagnosticCategory
{
    SystemResources = 0,
    StorageFilesystem = 1,
    UpdatesDrivers = 2,
    HelperAppsConfig = 3,
    NetworkConnectivity = 4,
    EventLogSecurity = 5,
    GraphicsRuntimesLogs = 6
}

/// <summary>
/// Metadata helpers for <see cref="DiagnosticCategory"/>.
/// </summary>
public static class DiagnosticCategoryExtensions
{
    /// <summary>
    /// Returns the German display title of the category.
    /// </summary>
    public static string GetDisplayName(this DiagnosticCategory category) => category switch
    {
        DiagnosticCategory.SystemResources => "System & Ressourcen",
        DiagnosticCategory.StorageFilesystem => "Speicher & Dateisystem",
        DiagnosticCategory.UpdatesDrivers => "Updates & Treiber",
        DiagnosticCategory.HelperAppsConfig => "Hilfsprogramme & Config",
        DiagnosticCategory.NetworkConnectivity => "Netzwerk & Tempo",
        DiagnosticCategory.EventLogSecurity => "Ereignisse & Sicherheit",
        DiagnosticCategory.GraphicsRuntimesLogs => "Grafik, Runtimes & Logs",
        _ => category.ToString()
    };

    /// <summary>
    /// Returns the German description of what the category checks.
    /// </summary>
    public static string GetDescription(this DiagnosticCategory category) => category switch
    {
        DiagnosticCategory.SystemResources => "CPU, Arbeitsspeicher, echte Laufzeit, ausstehender Neustart und Top-Prozesse.",
        DiagnosticCategory.StorageFilesystem => "Laufwerke, freier Speicherplatz, Schreibrechte und Cloud-Sync-Hinweise.",
        DiagnosticCategory.UpdatesDrivers => "Windows-Update-Stand und fehlerhafte Geräte im Geräte-Manager.",
        DiagnosticCategory.HelperAppsConfig => "Dienste, Hilfsprozesse, Konfigurationswerte und lokale Port-Belegung.",
        DiagnosticCategory.NetworkConnectivity => "Server-Erreichbarkeit, TLS, Proxy/VPN und optionaler Speedtest.",
        DiagnosticCategory.EventLogSecurity => "Ereignisanzeige (Abstürze), Antivirus, Firewall und Systemzeit.",
        DiagnosticCategory.GraphicsRuntimesLogs => "Monitore, DPI-Skalierung, GPU-Treiber, Runtimes und Log-Vorschau.",
        _ => string.Empty
    };
}
