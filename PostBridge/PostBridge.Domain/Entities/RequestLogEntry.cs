using System;

namespace PostBridge.Domain.Entities;

/// <summary>
/// A single HTTP request handled by the bridge, surfaced to the UI as a live log
/// so the user can see incoming print traffic in real time.
/// </summary>
public class RequestLogEntry
{
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string Method { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public int StatusCode { get; set; }
    public string ClientAddress { get; set; } = string.Empty;

    /// <summary>Value of the request's Origin header (empty if none).</summary>
    public string Origin { get; set; } = string.Empty;

    /// <summary>Label of the connection token used for this request (empty if none).</summary>
    public string TokenLabel { get; set; } = string.Empty;

    /// <summary>True for 2xx responses — lets the UI colour the row.</summary>
    public bool IsSuccess => StatusCode is >= 200 and < 300;

    /// <summary>Local time-of-day for the request log row.</summary>
    public string TimeText => Timestamp.ToLocalTime().ToString("HH:mm:ss");

    /// <summary>Short status word used by the badge (OK / Redirect / Client / Server).</summary>
    public string StatusText => StatusCode switch
    {
        >= 200 and < 300 => "OK",
        >= 300 and < 400 => "Redirect",
        >= 400 and < 500 => "Client",
        >= 500 => "Server",
        _ => "—",
    };

    /// <summary>Client IP, origin and token joined for the secondary detail line (blanks skipped).</summary>
    public string MetaText
    {
        get
        {
            var parts = new System.Collections.Generic.List<string>();
            if (!string.IsNullOrWhiteSpace(ClientAddress)) parts.Add(ClientAddress);
            if (!string.IsNullOrWhiteSpace(Origin)) parts.Add(Origin);
            if (!string.IsNullOrWhiteSpace(TokenLabel)) parts.Add("🔑 " + TokenLabel);
            return string.Join("   ·   ", parts);
        }
    }
}

