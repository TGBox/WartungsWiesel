using WartungsWiesel.Core.Diagnostics;
using Xunit;

namespace WartungsWiesel.Tests;

public sealed class EventLogFormattingTests
{
    [Fact]
    public void FormatGroupedEventHighlights_DeduplicatesRepeatedEventsAndPrioritizesRelevant()
    {
        var baseTime = new DateTimeOffset(2026, 11, 29, 4, 17, 0, TimeSpan.FromHours(1));
        var entries = new[]
        {
            new EventHighlightEntry(baseTime.AddHours(-2), "Microsoft-Windows-Perflib", 1005, "OpenLsaPerformanceData Fehler", IsRelevant: false),
            new EventHighlightEntry(baseTime.AddHours(1), "Microsoft-Windows-Perflib", 1005, "OpenLsaPerformanceData Fehler", IsRelevant: false),
            new EventHighlightEntry(baseTime, "disk", 7, "Fehlerhafter Block bei Gerät \\Device\\Harddisk4\\DR4.", IsRelevant: true),
            new EventHighlightEntry(baseTime.AddHours(1), "disk", 7, "Fehlerhafter Block bei Gerät \\Device\\Harddisk4\\DR4.", IsRelevant: true),
            new EventHighlightEntry(baseTime.AddHours(2), "disk", 7, "Fehlerhafter Block bei Gerät \\Device\\Harddisk4\\DR4.", IsRelevant: true)
        };

        string formatted = EventLogSecurityModule.FormatGroupedEventHighlights(entries);
        string[] lines = formatted.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(2, lines.Length);
        Assert.StartsWith("• [3× | zuletzt 29.11 06:17] disk (#7):", lines[0]);
        Assert.StartsWith("• [2× | zuletzt 29.11 05:17] Microsoft-Windows-Perflib (#1005):", lines[1]);
    }

    [Fact]
    public void FormatGroupedEventHighlights_EmptyInputReturnsEmptyString()
    {
        Assert.Equal(string.Empty, EventLogSecurityModule.FormatGroupedEventHighlights(Array.Empty<EventHighlightEntry>()));
    }
}
