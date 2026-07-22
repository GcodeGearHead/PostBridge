using System;

namespace PostBridge.Domain.Entities;

public class RequestLogEntry
{
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string Method { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public int StatusCode { get; set; }
    public string ClientAddress { get; set; } = string.Empty;

    public string Origin { get; set; } = string.Empty;

    public string TokenLabel { get; set; } = string.Empty;

    public string QueryString { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public string RequestHeaders { get; set; } = string.Empty;
    public string RequestBody { get; set; } = string.Empty;
    public string ResponseBody { get; set; } = string.Empty;
    public string Error { get; set; } = string.Empty;
    public long DurationMs { get; set; }

    public string FullPath => string.IsNullOrEmpty(QueryString) ? Path : Path + "?" + QueryString;

    public string DurationText => DurationMs >= 0 ? DurationMs + " ms" : "—";

    public bool HasError => !string.IsNullOrWhiteSpace(Error);

    public bool HasRequestBody => !string.IsNullOrWhiteSpace(RequestBody);

    public bool HasResponseBody => !string.IsNullOrWhiteSpace(ResponseBody);

    public bool IsSuccess => StatusCode is >= 200 and < 300;

    public string TimeText => Timestamp.ToLocalTime().ToString("HH:mm:ss");

    public string StatusText => StatusCode switch
    {
        >= 200 and < 300 => "OK",
        >= 300 and < 400 => "Redirect",
        >= 400 and < 500 => "Client",
        >= 500 => "Server",
        _ => "—",
    };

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

