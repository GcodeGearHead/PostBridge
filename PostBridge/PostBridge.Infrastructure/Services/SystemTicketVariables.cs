using System;
using System.Collections.Generic;
using System.Globalization;

namespace PostBridge.Infrastructure.Services;

public static class SystemTicketVariables
{
    public static IReadOnlyList<(string Name, string Description)> Definitions { get; } = new List<(string, string)>
    {
        ("date", "Fecha actual (yyyy-MM-dd)"),
        ("time", "Hora actual (HH:mm:ss)"),
        ("time_short", "Hora actual (HH:mm)"),
        ("datetime", "Fecha y hora (yyyy-MM-dd HH:mm:ss)"),
        ("year", "Año actual"),
        ("month", "Mes actual (01-12)"),
        ("month_name", "Nombre del mes"),
        ("day", "Día del mes (01-31)"),
        ("weekday", "Día de la semana"),
        ("hour", "Hora (00-23)"),
        ("minute", "Minuto (00-59)"),
        ("second", "Segundo (00-59)"),
        ("timestamp", "Marca de tiempo Unix"),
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
