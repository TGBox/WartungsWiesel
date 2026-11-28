namespace WartungsWiesel.Core.Models;

/// <summary>
/// Represents the evaluation status or execution state of a diagnostic check.
/// </summary>
public enum CheckSeverity
{
    Ok = 0,
    Info = 1,
    Warning = 2,
    Critical = 3,
    RequiresAdmin = 4,
    Error = 5,
    Pending = 6,
    Running = 7
}

/// <summary>
/// Helper extensions for localized labels and priority ordering of <see cref="CheckSeverity"/>.
/// </summary>
public static class CheckSeverityExtensions
{
    /// <summary>
    /// Returns the German UI display label for the given severity.
    /// </summary>
    public static string GetDisplayLabel(this CheckSeverity severity) => severity switch
    {
        CheckSeverity.Ok => "OK",
        CheckSeverity.Info => "Info",
        CheckSeverity.Warning => "Warnung",
        CheckSeverity.Critical => "Kritisch",
        CheckSeverity.RequiresAdmin => "Admin-Rechte erforderlich",
        CheckSeverity.Error => "Fehler",
        CheckSeverity.Pending => "Ausstehend",
        CheckSeverity.Running => "Läuft…",
        _ => "Unbekannt"
    };

    /// <summary>
    /// Returns the sort priority so the most urgent findings appear first.
    /// </summary>
    public static int GetSortPriority(this CheckSeverity severity) => severity switch
    {
        CheckSeverity.Critical => 0,
        CheckSeverity.Error => 1,
        CheckSeverity.Warning => 2,
        CheckSeverity.RequiresAdmin => 3,
        CheckSeverity.Running => 4,
        CheckSeverity.Pending => 5,
        CheckSeverity.Info => 6,
        CheckSeverity.Ok => 7,
        _ => 8
    };
}
