using System.Globalization;
using Jellyfin.Plugin.LiveSections.Configuration;

namespace Jellyfin.Plugin.LiveSections.Services;

/// <summary>Decides whether a section is inside its chosen hours.</summary>
public static class VisibilitySchedule
{
    public static bool TryParseTime(string? value, out TimeOnly time) =>
        TimeOnly.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    public static TimeZoneInfo ResolveTimeZone(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return TimeZoneInfo.Local;
        }

        return TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone)
            ? zone
            : throw new ArgumentException($"The time zone \"{id}\" isn't known to this server.");
    }

    public static bool IsVisible(SectionDefinition section, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (section.Visibility != SectionVisibility.DuringHours)
        {
            return true;
        }

        var local = TimeZoneInfo.ConvertTime(now, zone);
        return section.Hours.Any(range => Contains(range, local));
    }

    private static bool Contains(HoursRange range, DateTimeOffset local)
    {
        if (!TryParseTime(range.Start, out var start) || !TryParseTime(range.End, out var end) || start == end)
        {
            return false;
        }

        var time = TimeOnly.FromDateTime(local.DateTime);
        var today = range.Days.Contains(local.DayOfWeek);
        if (start < end)
        {
            return today && time >= start && time < end;
        }

        // Past midnight, the range belongs to the day it started on.
        var yesterday = range.Days.Contains(local.AddDays(-1).DayOfWeek);
        return (today && time >= start) || (yesterday && time < end);
    }
}
