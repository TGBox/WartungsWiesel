using System.Diagnostics;

namespace WartungsWiesel.Core.Services;

/// <summary>
/// Opens strictly allowlisted built-in Windows diagnostic consoles and Settings pages.
/// </summary>
public static class SystemJumpService
{
    private static readonly IReadOnlyDictionary<string, (string Target, string Label)> AllowedTargets =
        new Dictionary<string, (string Target, string Label)>(StringComparer.OrdinalIgnoreCase)
        {
            ["windows-update"] = ("ms-settings:windowsupdate", "Windows Update öffnen"),
            ["device-manager"] = ("devmgmt.msc", "Geräte-Manager öffnen"),
            ["services"] = ("services.msc", "Dienste öffnen"),
            ["event-viewer"] = ("eventvwr.msc", "Ereignisanzeige öffnen"),
            ["network-connections"] = ("ncpa.cpl", "Netzwerkverbindungen öffnen"),
            ["proxy-settings"] = ("ms-settings:network-proxy", "Proxy-Einstellungen öffnen"),
            ["date-time"] = ("ms-settings:dateandtime", "Datum & Uhrzeit öffnen"),
            ["display-settings"] = ("ms-settings:display", "Anzeigeeinstellungen öffnen"),
            ["storage-settings"] = ("ms-settings:storagesense", "Speicher-Einstellungen öffnen"),
            ["security-center"] = ("windowsdefender:", "Windows-Sicherheit öffnen")
        };

    /// <summary>
    /// Returns the localized button label for a known jump action ID, or null if unknown.
    /// </summary>
    public static string? GetActionLabel(string? jumpActionId)
    {
        if (string.IsNullOrWhiteSpace(jumpActionId))
            return null;

        return AllowedTargets.TryGetValue(jumpActionId, out var entry) ? entry.Label : null;
    }

    /// <summary>
    /// Launches an allowlisted Windows tool or Settings URI via ShellExecute.
    /// </summary>
    public static bool TryOpen(string? jumpActionId, out string? errorMessage)
    {
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(jumpActionId) ||
            !AllowedTargets.TryGetValue(jumpActionId, out var entry))
        {
            errorMessage = "Unbekannte oder nicht freigegebene Sprungmarke.";
            return false;
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = entry.Target,
                UseShellExecute = true
            };
            Process.Start(startInfo);
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = $"Konnte '{entry.Label}' nicht öffnen: {ex.Message}";
            return false;
        }
    }
}
