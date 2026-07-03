using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using PostBridge.Domain.Entities;

namespace PostBridge.Domain.Interfaces;

public interface IPrintBridgeServer
{
    /// <param name="exposeOnNetwork">
    /// When false the bridge only listens on localhost. When true it listens on
    /// all network interfaces so other devices on the LAN can print through it
    /// (pillar #5: conector local o de red). Network binding needs admin/urlacl.
    /// </param>
    /// <param name="allowedOrigins">CORS allow-list; empty/null allows any origin (*).</param>
    Task StartAsync(int port, string templateFilePath, bool exposeOnNetwork = false,
        IReadOnlyList<string>? allowedOrigins = null);

    Task StopAsync();

    /// <summary>Pushes updated application settings (tokens, flags) to the running bridge.</summary>
    void UpdateSettings(AppSettings settings);

    /// <summary>Raised on the thread pool after each request is handled (for the live log).</summary>
    event EventHandler<RequestLogEntry>? RequestLogged;

    /// <summary>Raised when token usage statistics change (usage recorded, token created/revoked/regenerated).</summary>
    event EventHandler? TokenUsageUpdated;
}
