using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;

namespace WartungsWiesel.Core.Services;

/// <summary>
/// Checks current Windows elevation status and allows explicit user-triggered UAC relaunch.
/// </summary>
public static class ElevationService
{
    /// <summary>
    /// Returns true if the current process runs with Administrator privileges.
    /// </summary>
    public static bool IsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Attempts to restart the current executable with UAC elevation.
    /// Returns false if the user cancelled the UAC prompt or elevation failed.
    /// </summary>
    public static bool TryRestartElevated(out string? errorMessage)
    {
        errorMessage = null;
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            errorMessage = "Der aktuelle Programmpfad konnte nicht ermittelt werden.";
            return false;
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Environment.CurrentDirectory
            };

            Process.Start(startInfo);
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            errorMessage = "Die Administrator-Abfrage (UAC) wurde abgebrochen.";
            return false;
        }
        catch (Exception ex)
        {
            errorMessage = $"Neustart mit Admin-Rechten fehlgeschlagen: {ex.Message}";
            return false;
        }
    }
}
