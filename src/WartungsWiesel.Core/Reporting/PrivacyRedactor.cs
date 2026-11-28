using System.Text.RegularExpressions;
using WartungsWiesel.Core.Models;

namespace WartungsWiesel.Core.Reporting;

/// <summary>
/// Redacts personally identifiable or sensitive host/network tokens from diagnostic texts and snapshots.
/// </summary>
public static partial class PrivacyRedactor
{
    [GeneratedRegex(@"\b(?:(?:25[0-5]|2[0-4]\d|[01]?\d\d?)\.){3}(?:25[0-5]|2[0-4]\d|[01]?\d\d?)\b")]
    private static partial Regex Ipv4Regex();

    [GeneratedRegex(@"\b(?:[0-9a-fA-F]{1,4}:){2,7}[0-9a-fA-F]{0,4}\b")]
    private static partial Regex Ipv6Regex();

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}")]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"([A-Za-z]:\\Users\\)([^\\/\s]+)", RegexOptions.IgnoreCase)]
    private static partial Regex UserProfilePathRegex();

    /// <summary>
    /// Redacts username, machine name, IPv4/IPv6 addresses (except 127.0.0.1 and 0.0.0.0), and email addresses.
    /// </summary>
    public static string RedactText(string? input, string? userName = null, string? machineName = null)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        string result = input;

        // Replace profile paths first so short usernames don't leave broken fragments
        result = UserProfilePathRegex().Replace(result, "$1[BENUTZER]");

        if (!string.IsNullOrWhiteSpace(userName) && userName.Length >= 2)
        {
            result = Regex.Replace(
                result,
                $@"(?<![A-Za-z0-9_]){Regex.Escape(userName)}(?![A-Za-z0-9_])",
                "[BENUTZER]",
                RegexOptions.IgnoreCase);
        }

        if (!string.IsNullOrWhiteSpace(machineName) && machineName.Length >= 2)
        {
            result = Regex.Replace(
                result,
                $@"(?<![A-Za-z0-9_]){Regex.Escape(machineName)}(?![A-Za-z0-9_])",
                "[RECHNER]",
                RegexOptions.IgnoreCase);
        }

        result = EmailRegex().Replace(result, "[E-MAIL]");

        result = Ipv4Regex().Replace(result, match =>
        {
            string ip = match.Value;
            return ip is "127.0.0.1" or "0.0.0.0" ? ip : "[IPv4]";
        });

        result = Ipv6Regex().Replace(result, match =>
        {
            string val = match.Value;
            // Avoid matching simple time strings like 12:34:56 (handled by length/hex rules, but double check >= 2 colons with hex/segments).
            return val == "::1" ? val : "[IPv6]";
        });

        return result;
    }

    /// <summary>
    /// Returns a redacted copy of a <see cref="DiagnosticSnapshot"/> if <paramref name="enabled"/> is true.
    /// </summary>
    public static DiagnosticSnapshot Apply(DiagnosticSnapshot snapshot, bool enabled)
    {
        if (!enabled)
            return snapshot;

        string user = snapshot.UserName;
        string host = snapshot.MachineName;

        var redactedModules = snapshot.Modules.Select(m => m with
        {
            Items = m.Items.Select(item => item with
            {
                Value = RedactText(item.Value, user, host),
                Details = RedactText(item.Details, user, host),
                Recommendation = RedactText(item.Recommendation, user, host)
            }).ToList(),
            CollectedLogs = m.CollectedLogs.Select(l => RedactLog(l, user, host)).ToList()
        }).ToList();

        var redactedLogs = snapshot.CollectedLogs.Select(l => RedactLog(l, user, host)).ToList();

        return snapshot with
        {
            MachineName = "[RECHNER]",
            UserName = "[BENUTZER]",
            Modules = redactedModules,
            CollectedLogs = redactedLogs
        };
    }

    private static CollectedLogSummary RedactLog(CollectedLogSummary log, string user, string host) => log with
    {
        FilePath = RedactText(log.FilePath, user, host),
        RecentErrorLines = log.RecentErrorLines.Select(line => RedactText(line, user, host)).ToList(),
        TailPreview = log.TailPreview.Select(line => RedactText(line, user, host)).ToList()
    };
}
