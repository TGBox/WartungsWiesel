using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using WartungsWiesel.Core.Models;

namespace WartungsWiesel.Core.Reporting;

/// <summary>
/// Exports a complete diagnostic ZIP archive containing HTML, Markdown, JSON data, and capped log copies.
/// </summary>
public static class ZipBundleExporter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static void Export(string outputZipPath, DiagnosticSnapshot snapshot, bool privacyMode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputZipPath);
        ArgumentNullException.ThrowIfNull(snapshot);

        string? directory = Path.GetDirectoryName(outputZipPath);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        var effective = PrivacyRedactor.Apply(snapshot, privacyMode);
        string markdown = MarkdownReportBuilder.Build(snapshot, privacyMode);
        string html = HtmlReportBuilder.Build(snapshot, privacyMode);
        string json = JsonSerializer.Serialize(effective, JsonOptions);

        if (File.Exists(outputZipPath))
            File.Delete(outputZipPath);

        using var archive = ZipFile.Open(outputZipPath, ZipArchiveMode.Create);

        WriteTextEntry(archive, "diagnose-bericht.html", html);
        WriteTextEntry(archive, "diagnose-bericht.md", markdown);
        WriteTextEntry(archive, "diagnose-daten.json", json);

        // Include raw or redacted log files (using original paths from snapshot before path redaction)
        int logIndex = 0;
        const long maxLogBytes = 2L * 1024 * 1024;

        foreach (var rawLog in snapshot.CollectedLogs)
        {
            if (!File.Exists(rawLog.FilePath))
                continue;

            logIndex++;
            string fileName = Path.GetFileName(rawLog.FilePath);
            string entryName = $"logs/{logIndex:D2}_{fileName}";

            try
            {
                using var sourceStream = new FileStream(rawLog.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (sourceStream.Length > maxLogBytes)
                    sourceStream.Seek(-maxLogBytes, SeekOrigin.End);

                using var reader = new StreamReader(sourceStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                if (sourceStream.Length > maxLogBytes)
                    reader.ReadLine();

                string content = reader.ReadToEnd();
                if (privacyMode)
                {
                    content = PrivacyRedactor.RedactText(content, snapshot.UserName, snapshot.MachineName);
                }

                WriteTextEntry(archive, entryName, content);
            }
            catch
            {
                // Skip locked or unreadable log file without failing the entire ZIP export.
            }
        }
    }

    private static void WriteTextEntry(ZipArchive archive, string entryName, string content)
    {
        var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }
}
