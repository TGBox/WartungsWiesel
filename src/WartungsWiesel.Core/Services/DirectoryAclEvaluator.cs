using System.Security.AccessControl;
using System.Security.Principal;

namespace WartungsWiesel.Core.Services;

/// <summary>
/// Result of a strictly read-only NTFS access evaluation for a directory.
/// </summary>
public sealed record DirectoryPermissionResult(
    string ExpandedPath,
    bool Exists,
    bool HasWriteAccess,
    bool? IsInCloudSyncFolder,
    string? CloudProviderName,
    string Details);

/// <summary>
/// Evaluates directory write permissions using NTFS ACL inspection without creating or modifying files.
/// </summary>
public static class DirectoryAclEvaluator
{
    private static readonly (string Marker, string Provider)[] CloudMarkers =
    [
        ("\\OneDrive", "OneDrive"),
        ("\\Dropbox", "Dropbox"),
        ("\\Google Drive", "Google Drive"),
        ("\\iCloudDrive", "iCloud Drive"),
        ("\\Nextcloud", "Nextcloud"),
        ("\\ownCloud", "ownCloud")
    ];

    /// <summary>
    /// Inspects NTFS ACLs for the current Windows user and checks whether the path lies inside a cloud sync folder.
    /// </summary>
    public static DirectoryPermissionResult Evaluate(string pathWithEnvVars)
    {
        var expanded = Environment.ExpandEnvironmentVariables(pathWithEnvVars);
        var (inCloud, provider) = DetectCloudSyncFolder(expanded);

        if (!Directory.Exists(expanded))
        {
            return new DirectoryPermissionResult(
                expanded,
                Exists: false,
                HasWriteAccess: false,
                IsInCloudSyncFolder: inCloud,
                CloudProviderName: provider,
                Details: "Verzeichnis existiert nicht.");
        }

        try
        {
            var dirInfo = new DirectoryInfo(expanded);
            var security = dirInfo.GetAccessControl(AccessControlSections.Access);
            var rules = security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier));

            using var identity = WindowsIdentity.GetCurrent();
            var userSids = new HashSet<SecurityIdentifier>();
            if (identity.User != null)
                userSids.Add(identity.User);

            if (identity.Groups != null)
            {
                foreach (var group in identity.Groups)
                {
                    if (group is SecurityIdentifier sid)
                        userSids.Add(sid);
                }
            }

            const FileSystemRights requiredWriteRights =
                FileSystemRights.CreateFiles |
                FileSystemRights.WriteData |
                FileSystemRights.Modify |
                FileSystemRights.FullControl;

            bool writeDenied = false;
            bool writeAllowed = false;

            foreach (FileSystemAccessRule rule in rules)
            {
                if (rule.IdentityReference is not SecurityIdentifier ruleSid || !userSids.Contains(ruleSid))
                    continue;

                bool matchesWrite = (rule.FileSystemRights & requiredWriteRights) != 0;
                if (!matchesWrite)
                    continue;

                if (rule.AccessControlType == AccessControlType.Deny)
                {
                    writeDenied = true;
                    break;
                }

                if (rule.AccessControlType == AccessControlType.Allow)
                {
                    writeAllowed = true;
                }
            }

            bool hasWrite = writeAllowed && !writeDenied;
            string detail = hasWrite
                ? "Schreibrechte via NTFS-ACL vorhanden."
                : writeDenied
                    ? "Schreibzugriff explizit durch NTFS-ACL verweigert (Deny)."
                    : "Keine passenden Schreibrechte in der NTFS-ACL gefunden.";

            return new DirectoryPermissionResult(
                expanded,
                Exists: true,
                HasWriteAccess: hasWrite,
                IsInCloudSyncFolder: inCloud,
                CloudProviderName: provider,
                Details: detail);
        }
        catch (UnauthorizedAccessException)
        {
            return new DirectoryPermissionResult(
                expanded,
                Exists: true,
                HasWriteAccess: false,
                IsInCloudSyncFolder: inCloud,
                CloudProviderName: provider,
                Details: "NTFS-ACL konnte mangels Berechtigung nicht gelesen werden.");
        }
        catch (Exception ex)
        {
            return new DirectoryPermissionResult(
                expanded,
                Exists: true,
                HasWriteAccess: false,
                IsInCloudSyncFolder: inCloud,
                CloudProviderName: provider,
                Details: $"Fehler bei ACL-Prüfung: {ex.Message}");
        }
    }

    /// <summary>
    /// Checks whether the given path appears to reside in a known cloud-synchronized directory.
    /// </summary>
    public static (bool IsCloudSync, string? Provider) DetectCloudSyncFolder(string expandedPath)
    {
        foreach (var (marker, provider) in CloudMarkers)
        {
            if (expandedPath.Contains(marker, StringComparison.OrdinalIgnoreCase))
                return (true, provider);
        }

        var oneDriveEnv = Environment.GetEnvironmentVariable("OneDrive");
        if (!string.IsNullOrWhiteSpace(oneDriveEnv) &&
            expandedPath.StartsWith(oneDriveEnv, StringComparison.OrdinalIgnoreCase))
        {
            return (true, "OneDrive");
        }

        var oneDriveCommercial = Environment.GetEnvironmentVariable("OneDriveCommercial");
        if (!string.IsNullOrWhiteSpace(oneDriveCommercial) &&
            expandedPath.StartsWith(oneDriveCommercial, StringComparison.OrdinalIgnoreCase))
        {
            return (true, "OneDrive Business");
        }

        return (false, null);
    }
}
