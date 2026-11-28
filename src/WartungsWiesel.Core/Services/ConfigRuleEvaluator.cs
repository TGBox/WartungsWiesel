using System.Text.Json;
using System.Xml.Linq;
using System.Xml.XPath;
using Microsoft.Win32;
using WartungsWiesel.Core.Configuration;
using WartungsWiesel.Core.Models;

namespace WartungsWiesel.Core.Services;

/// <summary>
/// Evaluates <see cref="ConfigCheckRule"/> entries across Registry, JSON, INI, and XML files.
/// </summary>
public static class ConfigRuleEvaluator
{
    public static DiagnosticItem Evaluate(ConfigCheckRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);

        try
        {
            string expandedLocation = Environment.ExpandEnvironmentVariables(rule.Location);
            (bool found, string? actualValue, string? readError) = rule.Format switch
            {
                ConfigFormat.Registry => ReadRegistryValue(expandedLocation, rule.KeyPath),
                ConfigFormat.Json => ReadJsonValue(expandedLocation, rule.KeyPath),
                ConfigFormat.Ini => ReadIniValue(expandedLocation, rule.KeyPath),
                ConfigFormat.Xml => ReadXmlValue(expandedLocation, rule.KeyPath),
                _ => (false, null, "Unbekanntes Konfigurationsformat.")
            };

            if (readError is not null)
            {
                if (rule.IsExamplePlaceholder)
                {
                    return new DiagnosticItem
                    {
                        Id = rule.Id,
                        Category = DiagnosticCategory.HelperAppsConfig,
                        Title = rule.DisplayName,
                        Value = "Beispielregel nicht konfiguriert",
                        Details = $"{readError} (Pfad: {expandedLocation})",
                        Recommendation = "Beispielregel bei Bedarf in CompanyDiagnosticProfile.cs auf eure Software anpassen.",
                        Severity = CheckSeverity.Info
                    };
                }

                return new DiagnosticItem
                {
                    Id = rule.Id,
                    Category = DiagnosticCategory.HelperAppsConfig,
                    Title = rule.DisplayName,
                    Value = "Nicht gefunden / nicht lesbar",
                    Details = $"{readError} (Ort: {expandedLocation}, Schlüssel: {rule.KeyPath})",
                    Recommendation = string.IsNullOrWhiteSpace(rule.FailureRecommendation)
                        ? "Prüfen, ob die Konfigurationsdatei oder der Registry-Eintrag vorhanden ist."
                        : rule.FailureRecommendation,
                    Severity = CheckSeverity.Warning
                };
            }

            if (!found)
            {
                if (rule.IsExamplePlaceholder)
                {
                    return new DiagnosticItem
                    {
                        Id = rule.Id,
                        Category = DiagnosticCategory.HelperAppsConfig,
                        Title = rule.DisplayName,
                        Value = "Beispielregel (Schlüssel nicht vorhanden)",
                        Details = $"Ort: {expandedLocation}, Schlüssel: {rule.KeyPath}",
                        Recommendation = "Beispielregel bei Bedarf in CompanyDiagnosticProfile.cs auf eure Software anpassen.",
                        Severity = CheckSeverity.Info
                    };
                }

                return new DiagnosticItem
                {
                    Id = rule.Id,
                    Category = DiagnosticCategory.HelperAppsConfig,
                    Title = rule.DisplayName,
                    Value = "Schlüssel fehlt",
                    Details = $"Erwartet: {rule.ExpectedValue} | Schlüssel: {rule.KeyPath}",
                    Recommendation = string.IsNullOrWhiteSpace(rule.FailureRecommendation)
                        ? "Fehlenden Konfigurationswert prüfen."
                        : rule.FailureRecommendation,
                    Severity = CheckSeverity.Warning
                };
            }

            bool matches = CompareValues(actualValue ?? string.Empty, rule.ExpectedValue, rule.Comparison);
            return new DiagnosticItem
            {
                Id = rule.Id,
                Category = DiagnosticCategory.HelperAppsConfig,
                Title = rule.DisplayName,
                Value = actualValue ?? "(leer)",
                Details = $"Ort: {expandedLocation} | Schlüssel: {rule.KeyPath} | Erwartet ({rule.Comparison}): {rule.ExpectedValue}",
                Recommendation = matches
                    ? string.Empty
                    : (string.IsNullOrWhiteSpace(rule.FailureRecommendation)
                        ? $"Wert weicht vom Sollwert '{rule.ExpectedValue}' ab."
                        : rule.FailureRecommendation),
                Severity = matches ? CheckSeverity.Ok : CheckSeverity.Warning
            };
        }
        catch (Exception ex)
        {
            return new DiagnosticItem
            {
                Id = rule.Id,
                Category = DiagnosticCategory.HelperAppsConfig,
                Title = rule.DisplayName,
                Value = "Auslesefehler",
                Details = ex.Message,
                Severity = CheckSeverity.Error
            };
        }
    }

    public static bool CompareValues(string actual, string expected, ConfigComparisonMode mode) => mode switch
    {
        ConfigComparisonMode.Exists => !string.IsNullOrEmpty(actual),
        ConfigComparisonMode.Equals => string.Equals(actual.Trim(), expected.Trim(), StringComparison.OrdinalIgnoreCase),
        ConfigComparisonMode.NotEquals => !string.Equals(actual.Trim(), expected.Trim(), StringComparison.OrdinalIgnoreCase),
        ConfigComparisonMode.Contains => actual.Contains(expected, StringComparison.OrdinalIgnoreCase),
        _ => false
    };

    private static (bool Found, string? Value, string? Error) ReadRegistryValue(string path, string valueName)
    {
        int firstSep = path.IndexOf('\\');
        if (firstSep <= 0)
            return (false, null, "Ungültiger Registry-Pfad.");

        string hiveName = path[..firstSep].ToUpperInvariant();
        string subKeyPath = path[(firstSep + 1)..];

        RegistryKey? baseKey = hiveName switch
        {
            "HKLM" or "HKEY_LOCAL_MACHINE" => Registry.LocalMachine,
            "HKCU" or "HKEY_CURRENT_USER" => Registry.CurrentUser,
            "HKCR" or "HKEY_CLASSES_ROOT" => Registry.ClassesRoot,
            _ => null
        };

        if (baseKey is null)
            return (false, null, $"Nicht unterstützter Registry-Hive: {hiveName}");

        using var subKey = baseKey.OpenSubKey(subKeyPath, writable: false);
        if (subKey is null)
            return (false, null, "Registry-Schlüssel existiert nicht.");

        object? raw = subKey.GetValue(valueName);
        if (raw is null)
            return (false, null, null);

        return (true, raw.ToString(), null);
    }

    public static (bool Found, string? Value, string? Error) ReadJsonValue(string filePath, string dotPath)
    {
        if (!File.Exists(filePath))
            return (false, null, "JSON-Datei nicht gefunden.");

        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var doc = JsonDocument.Parse(stream);

        JsonElement current = doc.RootElement;
        foreach (string segment in dotPath.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            if (current.ValueKind != JsonValueKind.Object)
                return (false, null, null);

            bool matched = false;
            foreach (var prop in current.EnumerateObject())
            {
                if (string.Equals(prop.Name, segment, StringComparison.OrdinalIgnoreCase))
                {
                    current = prop.Value;
                    matched = true;
                    break;
                }
            }

            if (!matched)
                return (false, null, null);
        }

        string? result = current.ValueKind switch
        {
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Null => null,
            JsonValueKind.String => current.GetString(),
            _ => current.ToString()
        };

        return (result is not null, result, null);
    }

    public static (bool Found, string? Value, string? Error) ReadIniValue(string filePath, string sectionAndKey)
    {
        if (!File.Exists(filePath))
            return (false, null, "INI-Datei nicht gefunden.");

        var parts = sectionAndKey.Split('.', 2, StringSplitOptions.RemoveEmptyEntries);
        string targetSection = parts.Length == 2 ? parts[0].Trim() : string.Empty;
        string targetKey = parts.Length == 2 ? parts[1].Trim() : sectionAndKey.Trim();

        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);

        string currentSection = string.Empty;
        while (reader.ReadLine() is { } rawLine)
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#'))
                continue;

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                currentSection = line[1..^1].Trim();
                continue;
            }

            int eq = line.IndexOf('=');
            if (eq <= 0)
                continue;

            string key = line[..eq].Trim();
            string val = line[(eq + 1)..].Trim();

            if (string.Equals(currentSection, targetSection, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(key, targetKey, StringComparison.OrdinalIgnoreCase))
            {
                return (true, val, null);
            }
        }

        return (false, null, null);
    }

    public static (bool Found, string? Value, string? Error) ReadXmlValue(string filePath, string xPath)
    {
        if (!File.Exists(filePath))
            return (false, null, "XML-Datei nicht gefunden.");

        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var doc = XDocument.Load(stream);
        object? eval = doc.XPathEvaluate(xPath);

        if (eval is string s)
            return (!string.IsNullOrEmpty(s), s, null);

        if (eval is IEnumerable<object> nodes)
        {
            var first = nodes.FirstOrDefault();
            if (first is XAttribute attr)
                return (true, attr.Value, null);
            if (first is XElement elem)
                return (true, elem.Value, null);
        }

        string? scalar = eval?.ToString();
        return (!string.IsNullOrEmpty(scalar), scalar, null);
    }
}
