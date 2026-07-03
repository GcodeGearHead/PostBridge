using System.Collections.Generic;

namespace PostBridge.Domain.Entities;

/// <summary>
/// Persisted application/connector configuration. Stored as JSON in the app's
/// local data folder (the idiomatic location for a packaged Windows app), next
/// to the ticket templates.
/// </summary>
public class AppSettings
{
    /// <summary>Whether the bridge listens on the whole LAN (pillar #5).</summary>
    public bool ExposeOnNetwork { get; set; }

    /// <summary>TCP port the bridge listens on.</summary>
    public int Port { get; set; } = 8080;

    /// <summary>Start the bridge/server automatically when the app launches.</summary>
    public bool AutoStartServer { get; set; } = true;

    /// <summary>Launch hidden in the system tray instead of showing the window.</summary>
    public bool StartMinimizedToTray { get; set; }

    /// <summary>Origins the user authorized for the bridge (CORS allow-list).</summary>
    public List<string> AllowedOrigins { get; set; } = new();

    /// <summary>Printers added manually over a raw transport (network IP:port or serial COM).</summary>
    public List<ConfiguredPrinter> ConfiguredPrinters { get; set; } = new();

    // --- Connection Tokens ---

    /// <summary>
    /// Whether token-based authentication is enabled. When true, clients must
    /// send a valid token in the <c>X-Bridge-Token</c> header or the request is
    /// rejected with 401. When false the bridge is open (localhost by default).
    /// </summary>
    public bool EnableTokenAuth { get; set; }

    /// <summary>
    /// Registered connection tokens. Each token identifies a client application
    /// and tracks its usage statistics.
    /// </summary>
    public List<ConnectionToken> ConnectionTokens { get; set; } = new();
}

