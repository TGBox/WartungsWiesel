using System.Text;
using WartungsWiesel.Core.Configuration;
using WartungsWiesel.Core.Models;

namespace WartungsWiesel.Core.Services;

/// <summary>
/// Safely collects recent log file tails and error highlights using shared read-only file access.
/// </summary>
public static class LogCollectorService
{
    private static readonly string[] ErrorMarkers = ["ERROR", "FATAL", "EXCEPTION", "CRITICAL", "FEHLER"];

    /// <summary>
    /// Scans all configured <see cref="LogSourceRule"/> locations and returns summaries for recent log files.
    /// </summary>
    public static IReadOnlyList<CollectedLogSummary> Collect(IEnumerable<LogSourceRule> rules)
    {
        var results = new List<CollectedLogSummary>();

        foreach (var rule in rules)
        {
            string expandedDir = Environment.ExpandEnvironmentVariables(rule.DirectoryWithEnvVars);
            if (!Directory.Exists(expandedDir))
                continue;

            try
            {
                var dir = new DirectoryInfo(expandedDir);
                var files = dir.EnumerateFiles(rule.SearchPattern, SearchOption.TopDirectoryOnly)
                    .OrderByDescending(f => f.LastWriteTimeUtc)
                    .Take(Math.Max(1, rule.MaxFiles))
                    .ToList();

                foreach (var file in files)
                {
                    var summary = InspectFile(rule.DisplayName, file, rule.MaxTailLines);
                    if (summary is not null)
                        results.Add(summary);
                }
            }
            catch
            {
                // Ignore inaccessible log directories so diagnostics continue uninterrupted.
            }
        }

        return results;
    }

    /// <summary>
    /// Reads the tail of a single log file safely, even while another process is actively writing to it.
    /// </summary>
    public static CollectedLogSummary? InspectFile(string sourceName, FileInfo file, int maxTailLines = 40)
    {
        if (!file.Exists)
            return null;

        try
        {
            const long maxBytesToScan = 2L * 1024 * 1024; // Read at most the last 2 MB per file.
            using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long length = stream.Length;
            if (length > maxBytesToScan)
            {
                stream.Seek(-maxBytesToScan, SeekOrigin.End);
            }

            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            if (length > maxBytesToScan)
            {
                // Discard partial first line after seeking into the middle of the file.
                reader.ReadLine();
            }

            var tailQueue = new Queue<string>(Math.Max(1, maxTailLines));
            var errorLines = new List<string>();
            int errorCount = 0;

            while (reader.ReadLine() is { } line)
            {
                if (tailQueue.Count >= maxTailLines)
                    tailQueue.Dequeue();
                tailQueue.Enqueue(line);

                if (ContainsErrorMarker(line))
                {
                    errorCount++;
                    errorLines.Add(line);
                    if (errorLines.Count > 25)
                        errorLines.RemoveAt(0);
                }
            }

            return new CollectedLogSummary
            {
                SourceName = sourceName,
                FilePath = file.FullName,
                FileSizeBytes = length,
                LastModified = new DateTimeOffset(file.LastWriteTime),
                ErrorLineCount = errorCount,
                RecentErrorLines = errorLines,
                TailPreview = tailQueue.ToList()
            };
        }
        catch
        {
            return null;
        }
    }

    private static bool ContainsErrorMarker(string line)
    {
        foreach (var marker in ErrorMarkers)
        {
            if (line.Contains(marker, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
