namespace WartungsWiesel.Core.Configuration;

/// <summary>
/// Supported configuration file or registry formats for <see cref="ConfigCheckRule"/>.
/// </summary>
public enum ConfigFormat
{
    Registry,
    Json,
    Ini,
    Xml
}

/// <summary>
/// Comparison modes for evaluating configuration values.
/// </summary>
public enum ConfigComparisonMode
{
    Equals,
    NotEquals,
    Contains,
    Exists
}

/// <summary>
/// Numeric warning and critical thresholds used across diagnostic modules.
/// </summary>
public sealed record DiagnosticThresholds
{
    public double DiskFreeWarningPercent { get; init; } = 15.0;
    public double DiskFreeCriticalPercent { get; init; } = 5.0;
    public double DiskFreeWarningGb { get; init; } = 15.0;
    public double DiskFreeCriticalGb { get; init; } = 5.0;

    public double CpuWarningPercent { get; init; } = 80.0;
    public double CpuCriticalPercent { get; init; } = 95.0;

    public double RamWarningPercent { get; init; } = 80.0;
    public double RamCriticalPercent { get; init; } = 92.0;

    public double UptimeWarningDays { get; init; } = 7.0;
    public double UptimeCriticalDays { get; init; } = 14.0;

    public double TempFolderWarningGb { get; init; } = 5.0;
    public double TempFolderCriticalGb { get; init; } = 15.0;

    public int UpdateAgeWarningDays { get; init; } = 45;
    public int UpdateAgeCriticalDays { get; init; } = 90;

    public int GpuDriverAgeWarningDays { get; init; } = 365;
    public int GpuDriverAgeCriticalDays { get; init; } = 730;

    public double ClockSkewWarningSeconds { get; init; } = 30.0;
    public double ClockSkewCriticalSeconds { get; init; } = 120.0;

    public double LatencyWarningMs { get; init; } = 120.0;
    public double LatencyCriticalMs { get; init; } = 300.0;

    public double DownloadSpeedWarningMbps { get; init; } = 10.0;
    public double DownloadSpeedCriticalMbps { get; init; } = 3.0;

    public int EventLogLookbackHours { get; init; } = 72;
    public int EventLogErrorWarningCount { get; init; } = 5;
    public int EventLogErrorCriticalCount { get; init; } = 20;
}

public sealed record ServiceCheckRule(
    string ServiceName,
    string DisplayName,
    bool Required,
    bool IsExamplePlaceholder = false);

public sealed record ProcessCheckRule(
    string ProcessName,
    string DisplayName,
    bool Required,
    bool IsExamplePlaceholder = false);

public sealed record ConfigCheckRule(
    string Id,
    string DisplayName,
    ConfigFormat Format,
    string Location,
    string KeyPath,
    string ExpectedValue,
    ConfigComparisonMode Comparison,
    bool IsExamplePlaceholder = false,
    string FailureRecommendation = "");

public sealed record PortCheckRule(
    int Port,
    string DisplayName,
    bool ExpectListening,
    bool IsExamplePlaceholder = false);

public sealed record DirectoryCheckRule(
    string DisplayName,
    string PathWithEnvVars,
    bool CheckWritePermission = true,
    bool CheckCloudSync = true,
    bool IsExamplePlaceholder = false);

public sealed record EndpointCheckRule(
    string DisplayName,
    string Host,
    int Port = 443,
    bool CheckTls = true,
    bool IsExamplePlaceholder = false);

public sealed record LogSourceRule(
    string DisplayName,
    string DirectoryWithEnvVars,
    string SearchPattern = "*.log",
    int MaxFiles = 3,
    int MaxTailLines = 40,
    bool IsExamplePlaceholder = false);

/// <summary>
/// Central in-code configuration profile for WartungsWiesel.
/// Replace or extend the example placeholders marked with <c>IsExamplePlaceholder = true</c>
/// with your company's actual services, helper processes, configuration files, log paths, and server endpoints.
/// </summary>
public static class CompanyDiagnosticProfile
{
    public static DiagnosticThresholds Thresholds { get; } = new();

    /// <summary>
    /// Windows services to inspect. Add your application or helper services here.
    /// </summary>
    public static IReadOnlyList<ServiceCheckRule> Services { get; } =
    [
        new("W32Time", "Windows-Zeitgeber (W32Time)", Required: false),
        new("Dnscache", "DNS-Client", Required: true),
        new(
            ServiceName: "BeispielHilfsDienst",
            DisplayName: "Beispiel: Firmen-Hilfsdienst",
            Required: true,
            IsExamplePlaceholder: true)
    ];

    /// <summary>
    /// Helper processes that should (or must not) run on the customer machine.
    /// </summary>
    public static IReadOnlyList<ProcessCheckRule> Processes { get; } =
    [
        new(
            ProcessName: "BeispielHilfsProzess",
            DisplayName: "Beispiel: Firmen-Agent / Hilfsprogramm",
            Required: true,
            IsExamplePlaceholder: true)
    ];

    /// <summary>
    /// Registry, JSON, INI, and XML settings to validate.
    /// </summary>
    public static IReadOnlyList<ConfigCheckRule> ConfigRules { get; } =
    [
        new(
            Id: "cfg-fast-startup",
            DisplayName: "Windows-Schnellstart (Fast Startup)",
            Format: ConfigFormat.Registry,
            Location: @"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Power",
            KeyPath: "HiberbootEnabled",
            ExpectedValue: "0",
            Comparison: ConfigComparisonMode.Equals,
            IsExamplePlaceholder: false,
            FailureRecommendation: "Windows-Schnellstart ist aktiviert. Bei Uptime-/Treiberproblemen einen vollständigen Neustart (\"Neu starten\") durchführen."),
        new(
            Id: "cfg-example-json",
            DisplayName: "Beispiel: JSON-Konfiguration (TLS aktiv)",
            Format: ConfigFormat.Json,
            Location: @"%PROGRAMDATA%\MusterSoftware\appsettings.json",
            KeyPath: "Server.UseTls",
            ExpectedValue: "true",
            Comparison: ConfigComparisonMode.Equals,
            IsExamplePlaceholder: true,
            FailureRecommendation: "In appsettings.json sicherstellen, dass Server.UseTls auf true gesetzt ist."),
        new(
            Id: "cfg-example-ini",
            DisplayName: "Beispiel: INI-Konfiguration (LogLevel)",
            Format: ConfigFormat.Ini,
            Location: @"%APPDATA%\MusterSoftware\config.ini",
            KeyPath: "General.LogLevel",
            ExpectedValue: "Info",
            Comparison: ConfigComparisonMode.Contains,
            IsExamplePlaceholder: true,
            FailureRecommendation: "LogLevel in config.ini prüfen."),
        new(
            Id: "cfg-example-xml",
            DisplayName: "Beispiel: XML-Konfiguration (Endpoint)",
            Format: ConfigFormat.Xml,
            Location: @"%PROGRAMDATA%\MusterSoftware\client.config",
            KeyPath: "string(/configuration/appSettings/add[@key='ApiUrl']/@value)",
            ExpectedValue: "https://",
            Comparison: ConfigComparisonMode.Contains,
            IsExamplePlaceholder: true,
            FailureRecommendation: "ApiUrl in client.config auf HTTPS-Endpunkt prüfen.")
    ];

    /// <summary>
    /// Local TCP ports to check (either expected to be listening or checked for port conflicts).
    /// </summary>
    public static IReadOnlyList<PortCheckRule> Ports { get; } =
    [
        new(
            Port: 8443,
            DisplayName: "Beispiel: Lokaler Hilfsdienst-Port (8443)",
            ExpectListening: true,
            IsExamplePlaceholder: true)
    ];

    /// <summary>
    /// Directories checked strictly read-only for NTFS write permissions and OneDrive/Dropbox sync conflicts.
    /// </summary>
    public static IReadOnlyList<DirectoryCheckRule> Directories { get; } =
    [
        new("Benutzer-Temp-Verzeichnis", "%TEMP%", CheckWritePermission: true, CheckCloudSync: true),
        new("Lokale Anwendungsdaten", "%LOCALAPPDATA%", CheckWritePermission: true, CheckCloudSync: true),
        new(
            DisplayName: "Beispiel: Programmdaten-Verzeichnis",
            PathWithEnvVars: @"%PROGRAMDATA%\MusterSoftware",
            CheckWritePermission: true,
            CheckCloudSync: true,
            IsExamplePlaceholder: true)
    ];

    /// <summary>
    /// Target endpoints tested for DNS resolution, TCP connect latency, and TLS certificate validity.
    /// Replace or append your own API, license, and update servers.
    /// </summary>
    public static IReadOnlyList<EndpointCheckRule> Endpoints { get; } =
    [
        new("Microsoft (Referenz-Endpunkt)", "www.microsoft.com", Port: 443, CheckTls: true),
        new("Cloudflare (Referenz-Endpunkt)", "cloudflare.com", Port: 443, CheckTls: true)
        // Example for your company backend:
        // new("Firmen-API / Lizenzserver", "api.example.com", Port: 443, CheckTls: true)
    ];

    /// <summary>
    /// HTTPS download URL used only when the support agent clicks the on-demand speed test button.
    /// </summary>
    public static string SpeedTestUrl => "https://speed.cloudflare.com/__down?bytes=15000000";

    /// <summary>
    /// Log directories inspected for recent errors and included in diagnostic ZIP exports.
    /// </summary>
    public static IReadOnlyList<LogSourceRule> LogSources { get; } =
    [
        new(
            DisplayName: "Beispiel: Firmen-Anwendungslogs",
            DirectoryWithEnvVars: @"%PROGRAMDATA%\MusterSoftware\Logs",
            SearchPattern: "*.log",
            MaxFiles: 3,
            MaxTailLines: 40,
            IsExamplePlaceholder: true),
        new(
            DisplayName: "Lokale Temp-Logs",
            DirectoryWithEnvVars: @"%LOCALAPPDATA%\Temp",
            SearchPattern: "*.log",
            MaxFiles: 2,
            MaxTailLines: 25,
            IsExamplePlaceholder: false)
    ];

    /// <summary>
    /// Windows Event Log provider names highlighted during crash & hardware error analysis.
    /// </summary>
    public static IReadOnlyList<string> RelevantEventSources { get; } =
    [
        ".NET Runtime",
        "Application Error",
        "Windows Error Reporting",
        "Disk",
        "ntfs",
        "Microsoft-Windows-Kernel-Power",
        "BugCheck"
    ];
}
