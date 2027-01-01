using System;
using System.Collections.Generic;
using System.Globalization;

namespace PostBridge.Infrastructure.Services;

public static class SystemTicketVariables
{
    public static IReadOnlyList<(string Name, string Description)> Definitions { get; } = new List<(string, string)>
    {
        ("date", "Current date (yyyy-MM-dd)"),
        ("time", "Current time (HH:mm:ss)"),
        ("time_short", "Current time (HH:mm)"),
        ("datetime", "Date and time (yyyy-MM-dd HH:mm:ss)"),
        ("year", "Current year"),
        ("month", "Current month (01-12)"),
        ("month_name", "Month name"),
        ("day", "Day of month (01-31)"),
        ("weekday", "Day of week"),
        ("hour", "Hour (00-23)"),
        ("minute", "Minute (00-59)"),
        ("second", "Second (00-59)"),
        ("timestamp", "Unix timestamp"),
    };

    public static Dictionary<string, string> Snapshot(DateTime now)
    {
        var culture = CultureInfo.CurrentCulture;
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["date"] = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["time"] = now.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
            ["time_short"] = now.ToString("HH:mm", CultureInfo.InvariantCulture),
            ["datetime"] = now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            ["year"] = now.ToString("yyyy", CultureInfo.InvariantCulture),
            ["month"] = now.ToString("MM", CultureInfo.InvariantCulture),
            ["month_name"] = culture.DateTimeFormat.GetMonthName(now.Month),
            ["day"] = now.ToString("dd", CultureInfo.InvariantCulture),
            ["weekday"] = culture.DateTimeFormat.GetDayName(now.DayOfWeek),
            ["hour"] = now.ToString("HH", CultureInfo.InvariantCulture),
            ["minute"] = now.ToString("mm", CultureInfo.InvariantCulture),
            ["second"] = now.ToString("ss", CultureInfo.InvariantCulture),
            ["timestamp"] = ((DateTimeOffset)now).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
        };
    }

    public static void ApplyDefaults(Dictionary<string, string> tokens)
    {
        foreach (var kvp in Snapshot(DateTime.Now))
            tokens.TryAdd(kvp.Key, kvp.Value);
    }
}
