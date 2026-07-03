using System.Collections.Generic;
using System.Text.Json;

namespace PostBridge.Domain.Entities;

public class PrintJob
{
    public string Id { get; set; } = System.Guid.NewGuid().ToString();
    public string PrinterName { get; set; } = string.Empty;

    /// <summary>Thermal paper width in millimetres (typically 58 or 80).</summary>
    public int PaperWidthMm { get; set; } = 80;

    /// <summary>
    /// Variable values sent by the client. Values can be:
    /// <list type="bullet">
    ///   <item><see cref="JsonValueKind.String"/> — plain text replacement.</item>
    ///   <item><see cref="JsonValueKind.Number"/> — formatted according to the variable's NumberFormat.</item>
    ///   <item><see cref="JsonValueKind.Array"/> — array of objects expanded by ArrayTable elements.</item>
    /// </list>
    /// </summary>
    public Dictionary<string, JsonElement> Variables { get; set; } = new();

    /// <summary>
    /// Legacy string-only variables for backward compatibility. If a client sends
    /// a flat <c>{ "key": "value" }</c> request, the bridge populates this instead
    /// and the encoder uses it transparently.
    /// </summary>
    public Dictionary<string, string>? LegacyVariables { get; set; }

    /// <summary>Optional ticket template ID. When null the active template is used.</summary>
    public string? TicketId { get; set; }

    /// <summary>Ticket-level typeface applied when rendering text via GDI (installed Windows printers).</summary>
    public string? FontFamily { get; set; }

    public IEnumerable<TicketElement> Elements { get; set; } = new List<TicketElement>();
    public bool IsCompleted { get; set; }
    public string? ErrorMessage { get; set; }

    /// <summary>
    /// Resolves a variable value as a plain string. Handles JsonElement String,
    /// Number, and legacy string variables transparently.
    /// </summary>
    public string? GetVariableString(string name)
    {
        if (Variables.TryGetValue(name, out var elem))
        {
            return elem.ValueKind switch
            {
                JsonValueKind.String => elem.GetString(),
                JsonValueKind.Number => elem.GetRawText(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => elem.GetRawText(),
            };
        }
        if (LegacyVariables != null && LegacyVariables.TryGetValue(name, out var legacy))
            return legacy;
        return null;
    }

    /// <summary>
    /// Resolves a variable value as a list of JSON objects (for Array variables).
    /// Returns null if the variable is not present or is not an array.
    /// </summary>
    public List<Dictionary<string, JsonElement>>? GetVariableArray(string name)
    {
        if (!Variables.TryGetValue(name, out var elem) || elem.ValueKind != JsonValueKind.Array)
            return null;

        var result = new List<Dictionary<string, JsonElement>>();
        foreach (var item in elem.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var row = new Dictionary<string, JsonElement>(System.StringComparer.OrdinalIgnoreCase);
            foreach (var prop in item.EnumerateObject())
                row[prop.Name] = prop.Value;
            result.Add(row);
        }
        return result;
    }
}
