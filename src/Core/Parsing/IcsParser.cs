using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DeskDot.Core.Parsing;

public sealed record ParsedIcsEvent(
    string? Uid,
    string Summary,
    DateTimeOffset StartLocal,
    DateTimeOffset? EndLocal,
    bool IsAllDay,
    string? Location);

public sealed record IcsParseResult(
    IReadOnlyList<ParsedIcsEvent> Events,
    int SkippedCount);

public static class IcsParser
{
    public const int MaxFileSizeBytes = 5 * 1024 * 1024;

    public static IcsParseResult Parse(string content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return new IcsParseResult([], 0);
        }

        List<string> lines = UnfoldLines(content);
        List<ParsedIcsEvent> events = [];
        int skipped = 0;

        bool inEvent = false;
        string? uid = null;
        string? summary = null;
        string? location = null;
        DateTimeOffset? dtStart = null;
        DateTimeOffset? dtEnd = null;
        bool isAllDay = false;

        foreach (string line in lines)
        {
            if (string.Equals(line, "BEGIN:VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                inEvent = true;
                uid = null;
                summary = null;
                location = null;
                dtStart = null;
                dtEnd = null;
                isAllDay = false;
                continue;
            }

            if (string.Equals(line, "END:VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                if (inEvent)
                {
                    if (!string.IsNullOrWhiteSpace(summary) && dtStart.HasValue)
                    {
                        events.Add(new ParsedIcsEvent(
                            uid,
                            summary,
                            dtStart.Value,
                            dtEnd,
                            isAllDay,
                            string.IsNullOrWhiteSpace(location) ? null : location));
                    }
                    else
                    {
                        skipped++;
                    }
                }

                inEvent = false;
                continue;
            }

            if (!inEvent)
            {
                continue;
            }

            int colonIdx = line.IndexOf(':');
            if (colonIdx <= 0)
            {
                continue;
            }

            string propHeader = line[..colonIdx];
            string rawValue = line[(colonIdx + 1)..];

            string propName = propHeader;
            string? tzid = null;
            bool valueIsDate = false;

            int semiIdx = propHeader.IndexOf(';');
            if (semiIdx >= 0)
            {
                propName = propHeader[..semiIdx];
                string[] parameters = propHeader[(semiIdx + 1)..].Split(';', StringSplitOptions.RemoveEmptyEntries);
                foreach (string param in parameters)
                {
                    int eqIdx = param.IndexOf('=');
                    if (eqIdx <= 0)
                    {
                        continue;
                    }

                    string paramKey = param[..eqIdx].Trim();
                    string paramVal = param[(eqIdx + 1)..].Trim().Trim('"');
                    if (string.Equals(paramKey, "TZID", StringComparison.OrdinalIgnoreCase))
                    {
                        tzid = paramVal;
                    }
                    else if (string.Equals(paramKey, "VALUE", StringComparison.OrdinalIgnoreCase) &&
                             string.Equals(paramVal, "DATE", StringComparison.OrdinalIgnoreCase))
                    {
                        valueIsDate = true;
                    }
                }
            }

            if (string.Equals(propName, "UID", StringComparison.OrdinalIgnoreCase))
            {
                uid = UnescapeIcsText(rawValue);
            }
            else if (string.Equals(propName, "SUMMARY", StringComparison.OrdinalIgnoreCase))
            {
                summary = UnescapeIcsText(rawValue);
            }
            else if (string.Equals(propName, "LOCATION", StringComparison.OrdinalIgnoreCase))
            {
                location = UnescapeIcsText(rawValue);
            }
            else if (string.Equals(propName, "DTSTART", StringComparison.OrdinalIgnoreCase))
            {
                if (TryParseIcsDateTime(rawValue, tzid, valueIsDate, out DateTimeOffset parsed, out bool parsedAllDay))
                {
                    dtStart = parsed;
                    isAllDay = parsedAllDay;
                }
            }
            else if (string.Equals(propName, "DTEND", StringComparison.OrdinalIgnoreCase))
            {
                if (TryParseIcsDateTime(rawValue, tzid, valueIsDate, out DateTimeOffset parsedEnd, out _))
                {
                    dtEnd = parsedEnd;
                }
            }
        }

        return new IcsParseResult(events, skipped);
    }

    public static List<string> UnfoldLines(string content)
    {
        List<string> result = [];
        using StringReader reader = new(content);
        StringBuilder? current = null;

        while (reader.ReadLine() is { } line)
        {
            if (line.Length > 0 && (line[0] == ' ' || line[0] == '\t'))
            {
                current?.Append(line.AsSpan(1));
                continue;
            }

            if (current is not null)
            {
                result.Add(current.ToString());
            }

            current = new StringBuilder(line);
        }

        if (current is not null)
        {
            result.Add(current.ToString());
        }

        return result;
    }

    public static bool TryParseIcsDateTime(
        string rawValue,
        string? tzid,
        bool explicitDateOnly,
        out DateTimeOffset localResult,
        out bool isAllDay)
    {
        localResult = default;
        isAllDay = false;
        string value = rawValue.Trim();
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        if (explicitDateOnly || value.Length == 8)
        {
            if (DateTime.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dateOnly))
            {
                isAllDay = true;
                TimeSpan offset = TimeZoneInfo.Local.GetUtcOffset(dateOnly);
                localResult = new DateTimeOffset(DateTime.SpecifyKind(dateOnly, DateTimeKind.Unspecified), offset);
                return true;
            }

            return false;
        }

        if (value.EndsWith('Z'))
        {
            if (DateTime.TryParseExact(
                    value,
                    "yyyyMMdd'T'HHmmss'Z'",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out DateTime utcDt))
            {
                localResult = new DateTimeOffset(utcDt, TimeSpan.Zero).ToLocalTime();
                return true;
            }

            return false;
        }

        if (DateTime.TryParseExact(value, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime floating))
        {
            TimeZoneInfo zone = ResolveTimeZone(tzid);
            TimeSpan offset = zone.GetUtcOffset(floating);
            DateTimeOffset dto = new(DateTime.SpecifyKind(floating, DateTimeKind.Unspecified), offset);
            localResult = dto.ToLocalTime();
            return true;
        }

        return false;
    }

    private static TimeZoneInfo ResolveTimeZone(string? tzid)
    {
        if (string.IsNullOrWhiteSpace(tzid))
        {
            return TimeZoneInfo.Local;
        }

        if (TimeZoneInfo.TryConvertIanaIdToWindowsId(tzid, out string? windowsId))
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(windowsId);
            }
            catch (TimeZoneNotFoundException)
            {
                // Fall through to direct lookup.
            }
            catch (InvalidTimeZoneException)
            {
                // Fall through.
            }
        }

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(tzid);
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.Local;
        }
        catch (InvalidTimeZoneException)
        {
            return TimeZoneInfo.Local;
        }
    }

    private static string UnescapeIcsText(string raw) =>
        raw.Replace(@"\n", "\n", StringComparison.OrdinalIgnoreCase)
           .Replace(@"\,", ",", StringComparison.Ordinal)
           .Replace(@"\;", ";", StringComparison.Ordinal)
           .Replace(@"\\", @"\", StringComparison.Ordinal)
           .Trim();
}
