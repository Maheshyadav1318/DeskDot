using System;
using DeskDot.Core.Parsing;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class IcsParserTests
{
    [Fact]
    public void Parse_UnfoldsLinesAndDecodesUtcAndEscapedText()
    {
        const string ics =
            "BEGIN:VCALENDAR\r\n" +
            "VERSION:2.0\r\n" +
            "BEGIN:VEVENT\r\n" +
            "UID:evt-folded-01@deskdot.local\r\n" +
            "DTSTART:20261201T143000Z\r\n" +
            "DTEND:20261201T153000Z\r\n" +
            "SUMMARY:Quarterly Engineering\r\n" +
            "  Review\\, Phase 1\\; Goals\r\n" +
            "LOCATION:Room 4B\\nBuilding C\r\n" +
            "END:VEVENT\r\n" +
            "END:VCALENDAR\r\n";

        IcsParseResult result = IcsParser.Parse(ics);

        Assert.Equal(0, result.SkippedCount);
        ParsedIcsEvent evt = Assert.Single(result.Events);
        Assert.Equal("evt-folded-01@deskdot.local", evt.Uid);
        Assert.Equal("Quarterly Engineering Review, Phase 1; Goals", evt.Summary);
        Assert.Equal("Room 4B\nBuilding C", evt.Location);
        Assert.False(evt.IsAllDay);

        DateTimeOffset expectedStartLocal = new DateTimeOffset(2026, 12, 1, 14, 30, 0, TimeSpan.Zero).ToLocalTime();
        Assert.Equal(expectedStartLocal, evt.StartLocal);
        Assert.NotNull(evt.EndLocal);
    }

    [Fact]
    public void Parse_HandlesAllDayDateAndTzidIanaZone()
    {
        const string ics =
            "BEGIN:VCALENDAR\r\n" +
            "BEGIN:VEVENT\r\n" +
            "UID:all-day-01\r\n" +
            "DTSTART;VALUE=DATE:20261225\r\n" +
            "SUMMARY:Winter Holiday\r\n" +
            "END:VEVENT\r\n" +
            "BEGIN:VEVENT\r\n" +
            "UID:ny-call-01\r\n" +
            "DTSTART;TZID=America/New_York:20261201T090000\r\n" +
            "SUMMARY:East Coast Sync\r\n" +
            "END:VEVENT\r\n" +
            "END:VCALENDAR\r\n";

        IcsParseResult result = IcsParser.Parse(ics);

        Assert.Equal(0, result.SkippedCount);
        Assert.Equal(2, result.Events.Count);

        ParsedIcsEvent allDay = result.Events[0];
        Assert.True(allDay.IsAllDay);
        Assert.Equal(new DateTime(2026, 12, 25), allDay.StartLocal.Date);

        ParsedIcsEvent nyCall = result.Events[1];
        Assert.False(nyCall.IsAllDay);
        DateTimeOffset expectedEstUtc = new(2026, 12, 1, 14, 0, 0, TimeSpan.Zero); // 09:00 EST (UTC-5) in Dec
        Assert.Equal(expectedEstUtc, nyCall.StartLocal.ToUniversalTime());
    }

    [Fact]
    public void Parse_SkipsInvalidEventsWithoutFailingBatch()
    {
        const string ics =
            "BEGIN:VCALENDAR\r\n" +
            "BEGIN:VEVENT\r\n" +
            "UID:missing-summary\r\n" +
            "DTSTART:20261201T100000Z\r\n" +
            "END:VEVENT\r\n" +
            "BEGIN:VEVENT\r\n" +
            "UID:bad-date\r\n" +
            "DTSTART:NOTADATE\r\n" +
            "SUMMARY:Broken Event\r\n" +
            "END:VEVENT\r\n" +
            "BEGIN:VEVENT\r\n" +
            "UID:good-one\r\n" +
            "DTSTART:20261202T110000Z\r\n" +
            "SUMMARY:Valid Event\r\n" +
            "END:VEVENT\r\n" +
            "END:VCALENDAR\r\n";

        IcsParseResult result = IcsParser.Parse(ics);

        Assert.Equal(2, result.SkippedCount);
        ParsedIcsEvent valid = Assert.Single(result.Events);
        Assert.Equal("good-one", valid.Uid);
        Assert.Equal("Valid Event", valid.Summary);
    }

    [Fact]
    public void Parse_EmptyContentReturnsZeroEvents()
    {
        IcsParseResult result = IcsParser.Parse("   \r\n ");
        Assert.Empty(result.Events);
        Assert.Equal(0, result.SkippedCount);
    }
}
