using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::PostBridge.Application.UseCases;
using global::PostBridge.Domain.Entities;
using global::PostBridge.Domain.Enums;
using global::PostBridge.Domain.Interfaces;
using global::PostBridge.Infrastructure.EscPos;
using global::PostBridge.Infrastructure.Services;

namespace PostBridge.Infrastructure.Bridge;

public class HttpBridgeServer : IPrintBridgeServer
{
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private string _templateFilePath = string.Empty;
    private readonly GetPrintersUseCase _getPrintersUseCase;
    private readonly PrintTicketUseCase _printTicketUseCase;
    private readonly EncodeTicketUseCase _encodeTicketUseCase;
    private readonly IRequestLogRepository? _requestRepo;

    private IReadOnlyList<string> _allowedOrigins = Array.Empty<string>();
    private AppSettings? _settings;
    private DateTime _startedAt;
    private static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(5) };

    /// <summary>Raised after each request is handled, for the UI's live request log.</summary>
    public event EventHandler<RequestLogEntry>? RequestLogged;

    /// <summary>Raised when token usage statistics change (usage recorded, token created/revoked/regenerated).</summary>
    public event EventHandler? TokenUsageUpdated;

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    public HttpBridgeServer(
        GetPrintersUseCase getPrintersUseCase,
        PrintTicketUseCase printTicketUseCase,
        EncodeTicketUseCase encodeTicketUseCase,
        IRequestLogRepository? requestRepo = null)
    {
        _getPrintersUseCase = getPrintersUseCase;
        _printTicketUseCase = printTicketUseCase;
        _encodeTicketUseCase = encodeTicketUseCase;
        _requestRepo = requestRepo;
    }

    private string TemplatesFilePath =>
        Path.Combine(Path.GetDirectoryName(_templateFilePath) ?? string.Empty, "ticket_templates.json");

    /// <summary>Pushes updated application settings (tokens, flags) to the running bridge.</summary>
    public void UpdateSettings(AppSettings settings) => _settings = settings;

    public Task StartAsync(int port, string templateFilePath, bool exposeOnNetwork = false,
        IReadOnlyList<string>? allowedOrigins = null)
    {
        _templateFilePath = templateFilePath;
        _allowedOrigins = allowedOrigins ?? Array.Empty<string>();
        _startedAt = DateTime.UtcNow;
        _cts = new CancellationTokenSource();
        _listener = new HttpListener();

        if (exposeOnNetwork)
        {
            try
            {
                _listener.Prefixes.Add($"http://+:{port}/");
                _listener.Start();
            }
            catch (HttpListenerException)
            {
                _listener.Close();
                _listener = new HttpListener();
                _listener.Prefixes.Add($"http://localhost:{port}/");
                _listener.Start();
            }
        }
        else
        {
            _listener.Prefixes.Add($"http://localhost:{port}/");
            _listener.Start();
        }

        Task.Run(() => AcceptRequestsAsync(_cts.Token), _cts.Token);
        return Task.CompletedTask;
    }

    public Task StopAsync()
    {
        _cts?.Cancel();
        _listener?.Stop();
        _listener?.Close();
        return Task.CompletedTask;
    }

    private async Task AcceptRequestsAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested && _listener != null && _listener.IsListening)
        {
            try
            {
                var context = await _listener.GetContextAsync();
                _ = ProcessRequestAsync(context);
            }
            catch (HttpListenerException) { }
            catch (Exception) { }
        }
    }

    private async Task ProcessRequestAsync(HttpListenerContext context)
    {
        var request = context.Request;
        var response = context.Response;

        // Capture request details up front: once a handler calls response.Close()
        // the underlying HttpListenerRequest is disposed and properties such as
        // RemoteEndPoint throw ObjectDisposedException. Reading them here keeps the
        // request log working regardless of when the response is closed.
        var captured = new CapturedRequest(
            request.HttpMethod,
            request.Url?.AbsolutePath ?? "/",
            request.RemoteEndPoint?.Address?.ToString() ?? string.Empty,
            request.Headers["Origin"] ?? string.Empty,
            request.Headers["X-Bridge-Token"]);

        try
        {
            ApplyCorsHeaders(request, response);

            if (request.HttpMethod == "OPTIONS")
            {
                response.StatusCode = (int)HttpStatusCode.NoContent;
                response.Close();
                return;
            }

            var method = request.HttpMethod;
            var segments = (request.Url?.AbsolutePath ?? "/")
                .Split('/', StringSplitOptions.RemoveEmptyEntries)
                .Select(Uri.UnescapeDataString)
                .ToArray();

            if (segments.Length == 0 && method == "GET")
            {
                await WriteJsonAsync(response, BuildIndex());
                return;
            }

            // --- Public endpoints (no auth required) ---

            // GET /health
            if (segments.Length == 1 && segments[0] == "health" && method == "GET")
            {
                await HandleHealth(response);
                return;
            }

            // GET /tokens/{id}/validate
            if (segments.Length == 3 && segments[0] == "tokens" && segments[2] == "validate" && method == "GET")
            {
                await HandleValidateToken(request, response, segments[1]);
                return;
            }

            // --- Auth check: everything past public endpoints requires authorization ---
            if (!IsAuthorized(request))
            {
                response.StatusCode = (int)HttpStatusCode.Unauthorized;
                await WriteJsonAsync(response, new { error = "Unauthorized: missing or invalid connection token (X-Bridge-Token)" });
                return;
            }

            if (segments.Length >= 1 && segments[0] == "printers")
            {
                if (segments.Length == 1 && method == "GET") { await HandleListPrinters(response); return; }
                if (segments.Length == 2 && segments[1] == "connect" && method == "POST") { await HandleConnectPrinter(request, response); return; }
                if (segments.Length == 2 && method == "GET") { await HandlePrinterInfo(response, segments[1]); return; }
            }

            if (segments.Length >= 1 && segments[0] == "tickets")
            {
                if (segments.Length == 1 && method == "GET") { await HandleListTickets(response); return; }
                if (segments.Length == 3 && segments[2] == "preview" && method == "GET") { await HandleTicketPreview(response, segments[1]); return; }
                if (segments.Length == 3 && segments[2] == "variables" && method == "GET") { await HandleTicketVariables(response, segments[1]); return; }
                if (segments.Length == 3 && segments[2] == "escpos" && (method == "GET" || method == "POST")) { await HandleTicketEscPos(request, response, segments[1]); return; }
                if (segments.Length == 2 && method == "GET") { await HandleTicketDetail(response, segments[1]); return; }
            }

            if (segments.Length == 1 && segments[0] == "print" && method == "POST")
            {
                await HandlePrint(request, response);
                return;
            }

            if (segments.Length == 1 && segments[0] == "simulate" && method == "POST")
            {
                await HandleSimulate(request, response);
                return;
            }

            // --- Token management endpoints (require auth) ---

            if (segments.Length >= 1 && segments[0] == "clients")
            {
                if (segments.Length == 1 && method == "GET") { await HandleListClients(response); return; }
            }

            if (segments.Length >= 1 && segments[0] == "tokens")
            {
                if (segments.Length == 1 && method == "POST") { await HandleCreateToken(request, response); return; }
                if (segments.Length == 2 && method == "DELETE") { await HandleDeleteToken(response, segments[1]); return; }
                if (segments.Length == 3 && segments[2] == "regenerate" && method == "POST") { await HandleRegenerateToken(response, segments[1]); return; }
            }

            response.StatusCode = (int)HttpStatusCode.NotFound;
            await WriteJsonAsync(response, new { error = "Not found" });
        }
        catch (Exception ex)
        {
            response.StatusCode = (int)HttpStatusCode.InternalServerError;
            await WriteJsonAsync(response, new { error = ex.Message });
        }
        finally
        {
            RaiseRequestLog(captured, response);
        }
    }

    // --- Health ---

    private async Task HandleHealth(HttpListenerResponse response)
    {
        var uptime = DateTime.UtcNow - _startedAt;
        var parts = new List<string>();
        if (uptime.Days > 0) parts.Add($"{uptime.Days}d");
        if (uptime.Hours > 0) parts.Add($"{uptime.Hours}h");
        parts.Add($"{uptime.Minutes}m");

        await WriteJsonAsync(response, new
        {
            status = "ok",
            version = "2.0.0",
            uptime = string.Join(" ", parts),
            uptimeSeconds = (long)uptime.TotalSeconds,
        });
    }

    // --- Token validation (public, no auth) ---

    private async Task HandleValidateToken(HttpListenerRequest request, HttpListenerResponse response, string tokenId)
    {
        var tokens = _settings?.ConnectionTokens;
        if (tokens == null)
        {
            await WriteJsonAsync(response, new { valid = false, label = (string?)null, requestCount = 0L });
            return;
        }

        var bridgeToken = request.Headers["X-Bridge-Token"];
        var match = tokens.FirstOrDefault(t =>
            string.Equals(t.Id, tokenId, StringComparison.OrdinalIgnoreCase) && t.IsActive);

        if (match == null || string.IsNullOrEmpty(bridgeToken) || !string.Equals(match.Token, bridgeToken, StringComparison.Ordinal))
        {
            await WriteJsonAsync(response, new { valid = false, label = (string?)null, requestCount = 0L });
            return;
        }

        await WriteJsonAsync(response, new { valid = true, label = match.Label, requestCount = match.RequestCount });
    }

    // --- Client / token management (requires auth) ---

    private async Task HandleListClients(HttpListenerResponse response)
    {
        var tokens = _settings?.ConnectionTokens ?? new List<ConnectionToken>();
        var list = tokens.Select(t => new
        {
            id = t.Id,
            label = t.Label,
            tokenPreview = t.TokenPreview,
            createdAt = t.CreatedAt,
            lastUsedAt = t.LastUsedAt,
            lastClientIp = t.LastClientIp,
            requestCount = t.RequestCount,
            isActive = t.IsActive,
        });
        await WriteJsonAsync(response, list);
    }

    private async Task HandleCreateToken(HttpListenerRequest request, HttpListenerResponse response)
    {
        using var reader = new StreamReader(request.InputStream, request.ContentEncoding ?? Encoding.UTF8);
        var body = await reader.ReadToEndAsync();

        string? label = null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("label", out var lbl))
                label = lbl.GetString();
        }
        catch { }

        if (string.IsNullOrWhiteSpace(label))
        {
            response.StatusCode = (int)HttpStatusCode.BadRequest;
            await WriteJsonAsync(response, new { error = "label is required" });
            return;
        }

        var token = new ConnectionToken { Label = label };
        _settings?.ConnectionTokens.Add(token);
        TokenUsageUpdated?.Invoke(this, EventArgs.Empty);

        await WriteJsonAsync(response, new
        {
            id = token.Id,
            label = token.Label,
            token = token.Token,
            createdAt = token.CreatedAt,
            isActive = token.IsActive,
        });
    }

    private async Task HandleDeleteToken(HttpListenerResponse response, string tokenId)
    {
        var match = _settings?.ConnectionTokens.FirstOrDefault(t =>
            string.Equals(t.Id, tokenId, StringComparison.OrdinalIgnoreCase));

        if (match == null)
        {
            response.StatusCode = (int)HttpStatusCode.NotFound;
            await WriteJsonAsync(response, new { error = $"Token '{tokenId}' not found" });
            return;
        }

        match.IsActive = false;
        TokenUsageUpdated?.Invoke(this, EventArgs.Empty);
        await WriteJsonAsync(response, new { id = match.Id, label = match.Label, isActive = match.IsActive });
    }

    private async Task HandleRegenerateToken(HttpListenerResponse response, string tokenId)
    {
        var match = _settings?.ConnectionTokens.FirstOrDefault(t =>
            string.Equals(t.Id, tokenId, StringComparison.OrdinalIgnoreCase));

        if (match == null)
        {
            response.StatusCode = (int)HttpStatusCode.NotFound;
            await WriteJsonAsync(response, new { error = $"Token '{tokenId}' not found" });
            return;
        }

        match.Regenerate();
        TokenUsageUpdated?.Invoke(this, EventArgs.Empty);

        await WriteJsonAsync(response, new
        {
            id = match.Id,
            label = match.Label,
            token = match.Token,
            createdAt = match.CreatedAt,
            isActive = match.IsActive,
        });
    }

    // --- CORS ---

    private void ApplyCorsHeaders(HttpListenerRequest request, HttpListenerResponse response)
    {
        string? origin = request.Headers["Origin"];
        if (_allowedOrigins.Count == 0)
        {
            response.AppendHeader("Access-Control-Allow-Origin", "*");
        }
        else if (origin != null && _allowedOrigins.Any(o => string.Equals(o, origin, StringComparison.OrdinalIgnoreCase)))
        {
            response.AppendHeader("Access-Control-Allow-Origin", origin);
            response.AppendHeader("Vary", "Origin");
        }
        // Otherwise no allow-origin header is sent and the browser blocks the cross-origin call.

        response.AppendHeader("Access-Control-Allow-Methods", "GET, POST, DELETE, OPTIONS");
        response.AppendHeader("Access-Control-Allow-Headers", "Content-Type, X-Bridge-Token");
    }

    // --- Auth ---

    private bool IsAuthorized(HttpListenerRequest request)
    {
        // Token auth check (when enabled, a valid connection token is required).
        if (_settings?.EnableTokenAuth == true)
        {
            var bridgeToken = request.Headers["X-Bridge-Token"];
            if (string.IsNullOrEmpty(bridgeToken)) return false;

            var match = _settings.ConnectionTokens
                .FirstOrDefault(t => t.IsActive && string.Equals(t.Token, bridgeToken, StringComparison.Ordinal));

            if (match == null) return false;

            var clientIp = request.RemoteEndPoint?.Address?.ToString() ?? string.Empty;
            match.RecordUsage(clientIp);
            TokenUsageUpdated?.Invoke(this, EventArgs.Empty);
        }

        return true;
    }

    private void RaiseRequestLog(CapturedRequest captured, HttpListenerResponse response)
    {
        try
        {
            int status;
            try { status = response.StatusCode; } catch { status = 0; }

            string tokenLabel = string.Empty;
            if (_settings?.EnableTokenAuth == true && !string.IsNullOrEmpty(captured.BridgeToken))
            {
                var match = _settings.ConnectionTokens
                    .FirstOrDefault(t => string.Equals(t.Token, captured.BridgeToken, StringComparison.Ordinal));
                if (match != null)
                    tokenLabel = match.Label;
            }

            var entry = new RequestLogEntry
            {
                Method = captured.Method,
                Path = captured.Path,
                StatusCode = status,
                ClientAddress = captured.ClientAddress,
                Origin = captured.Origin,
                TokenLabel = tokenLabel,
            };

            try { _requestRepo?.Add(entry); } catch { }

            RequestLogged?.Invoke(this, entry);
        }
        catch { /* logging must never take down the request loop */ }
    }

    /// <summary>Request fields snapshotted before the response is closed (and the request disposed).</summary>
    private readonly record struct CapturedRequest(
        string Method, string Path, string ClientAddress, string Origin, string? BridgeToken);

    private static object BuildIndex() => new
    {
        name = "PostBridge",
        endpoints = new[]
        {
            new { method = "GET",    path = "/health",                  description = "Health check (public, no auth)" },
            new { method = "GET",    path = "/printers",                description = "List available printers" },
            new { method = "GET",    path = "/printers/{name}",         description = "Get info for one printer" },
            new { method = "POST",   path = "/printers/connect",        description = "Check/connect to a printer ({ printerName })" },
            new { method = "GET",    path = "/tickets",                 description = "List saved ticket templates" },
            new { method = "GET",    path = "/tickets/{id}",            description = "Get a ticket template (use 'active' for the current one)" },
            new { method = "GET",    path = "/tickets/{id}/preview",    description = "HTML preview of a ticket ('active' allowed)" },
            new { method = "GET",    path = "/tickets/{id}/variables",  description = "List the variables a ticket defines (name, default, description)" },
            new { method = "POST",   path = "/tickets/{id}/escpos",     description = "Raw ESC/POS bytes for a ticket (application/octet-stream) to send over WebUSB. Body { variables }; query overrides: paper (mm), codepage, cut (true/false). GET uses defaults." },
            new { method = "POST",   path = "/print",                   description = "Print a ticket ({ printerName, ticketId?, variables }) - {{name}} tokens are replaced by the sent values, falling back to each variable's default" },
            new { method = "POST",   path = "/simulate",                description = "Simulate generating a ticket without printing - returns the resolved lines and metadata ({ printerName?, ticketId?, variables })" },
            new { method = "GET",    path = "/clients",                 description = "List registered connection tokens (sanitized, no secrets)" },
            new { method = "POST",   path = "/tokens",                  description = "Create a new connection token ({ label })" },
            new { method = "DELETE", path = "/tokens/{id}",             description = "Revoke a connection token" },
            new { method = "POST",   path = "/tokens/{id}/regenerate",  description = "Regenerate a connection token's secret" },
            new { method = "GET",    path = "/tokens/{id}/validate",    description = "Validate a connection token (public, no auth, requires X-Bridge-Token header)" },
        }
    };

    // --- Printers ---

    private async Task HandleListPrinters(HttpListenerResponse response)
    {
        var printers = await _getPrintersUseCase.ExecuteAsync();
        await WriteJsonAsync(response, printers);
    }

    private async Task HandlePrinterInfo(HttpListenerResponse response, string name)
    {
        var printers = await _getPrintersUseCase.ExecuteAsync();
        var match = printers?.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        if (match == null)
        {
            response.StatusCode = (int)HttpStatusCode.NotFound;
            await WriteJsonAsync(response, new { error = $"Printer '{name}' not found" });
            return;
        }
        await WriteJsonAsync(response, match);
    }

    private async Task HandleConnectPrinter(HttpListenerRequest request, HttpListenerResponse response)
    {
        using var reader = new StreamReader(request.InputStream, request.ContentEncoding ?? Encoding.UTF8);
        var body = await reader.ReadToEndAsync();

        string? printerName = null;
        try { printerName = JsonSerializer.Deserialize<ConnectRequest>(body, JsonOpts)?.PrinterName; }
        catch { }

        if (string.IsNullOrWhiteSpace(printerName))
        {
            response.StatusCode = (int)HttpStatusCode.BadRequest;
            await WriteJsonAsync(response, new { connected = false, error = "printerName is required" });
            return;
        }

        var printers = await _getPrintersUseCase.ExecuteAsync();
        var match = printers?.FirstOrDefault(p => string.Equals(p.Name, printerName, StringComparison.OrdinalIgnoreCase));
        if (match == null)
        {
            response.StatusCode = (int)HttpStatusCode.NotFound;
            await WriteJsonAsync(response, new { connected = false, error = $"Printer '{printerName}' not found" });
            return;
        }

        await WriteJsonAsync(response, new { connected = true, printer = match });
    }

    // --- Tickets ---

    private async Task HandleListTickets(HttpListenerResponse response)
    {
        var project = LoadProject();
        var summaries = project.Templates.Select(t => new
        {
            id = t.Id,
            name = t.Name,
            paperWidthMm = t.PaperWidthMm,
            elements = t.Elements.Count,
            isActive = t.Id == project.ActiveId
        });
        await WriteJsonAsync(response, summaries);
    }

    private async Task HandleTicketDetail(HttpListenerResponse response, string id)
    {
        var template = ResolveTemplate(id);
        if (template == null)
        {
            response.StatusCode = (int)HttpStatusCode.NotFound;
            await WriteJsonAsync(response, new { error = $"Ticket '{id}' not found" });
            return;
        }
        await WriteJsonAsync(response, template);
    }

    private async Task HandleTicketPreview(HttpListenerResponse response, string id)
    {
        var template = ResolveTemplate(id);
        if (template == null)
        {
            response.StatusCode = (int)HttpStatusCode.NotFound;
            await WriteJsonAsync(response, new { error = $"Ticket '{id}' not found" });
            return;
        }
        await WriteHtmlAsync(response, TicketHtmlRenderer.Render(template));
    }

    private async Task HandleTicketVariables(HttpListenerResponse response, string id)
    {
        var template = ResolveTemplate(id);
        if (template == null)
        {
            response.StatusCode = (int)HttpStatusCode.NotFound;
            await WriteJsonAsync(response, new { error = $"Ticket '{id}' not found" });
            return;
        }

        var variables = template.Variables.Select(v => new
        {
            name = v.Name,
            token = v.Token,
            type = v.Type.ToString(),
            @default = v.DefaultValue,
            description = v.Description,
            numberFormat = v.NumberFormat,
        });
        await WriteJsonAsync(response, new
        {
            ticketId = template.Id,
            ticketName = template.Name,
            variables,
        });
    }

    // --- Print ---

    private async Task HandlePrint(HttpListenerRequest request, HttpListenerResponse response)
    {
        var jobRequest = await BuildPrintJobAsync(request);
        if (jobRequest == null)
        {
            response.StatusCode = (int)HttpStatusCode.BadRequest;
            await WriteJsonAsync(response, new { error = "Invalid print job" });
            return;
        }

        var result = await _printTicketUseCase.ExecuteAsync(jobRequest, "HTTP");
        await WriteJsonAsync(response, new { success = result, error = jobRequest.ErrorMessage });
    }

    private async Task HandleSimulate(HttpListenerRequest request, HttpListenerResponse response)
    {
        var jobRequest = await BuildPrintJobAsync(request);
        if (jobRequest == null)
        {
            response.StatusCode = (int)HttpStatusCode.BadRequest;
            await WriteJsonAsync(response, new { error = "Invalid print job" });
            return;
        }

        var lines = new List<string>();
        foreach (var el in jobRequest.Elements ?? Enumerable.Empty<TicketElement>())
        {
            if (!string.IsNullOrEmpty(el.ContentPreview))
                lines.Add(el.ContentPreview);
            if (el.Columns != null && el.Columns.Count > 0)
                lines.Add(string.Join("  |  ", el.Columns.Select(c => c.Text)));
        }

        await WriteJsonAsync(response, new
        {
            simulated = true,
            printed = false,
            printerName = jobRequest.PrinterName,
            ticketId = jobRequest.TicketId,
            paperWidthMm = jobRequest.PaperWidthMm,
            elementCount = jobRequest.Elements?.Count() ?? 0,
            lines,
        });
    }

    private async Task<PrintJob?> BuildPrintJobAsync(HttpListenerRequest request)
    {
        using var reader = new StreamReader(request.InputStream, request.ContentEncoding ?? Encoding.UTF8);
        var body = await reader.ReadToEndAsync();

        // Parse with JsonDocument to handle both legacy Dict<string,string> and new Dict<string,JsonElement>
        PrintJob? jobRequest = null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            jobRequest = new PrintJob();

            if (root.TryGetProperty("printerName", out var pn))
                jobRequest.PrinterName = pn.GetString() ?? string.Empty;
            else if (root.TryGetProperty("PrinterName", out var pn2))
                jobRequest.PrinterName = pn2.GetString() ?? string.Empty;

            if (root.TryGetProperty("ticketId", out var tid))
                jobRequest.TicketId = tid.GetString();
            else if (root.TryGetProperty("TicketId", out var tid2))
                jobRequest.TicketId = tid2.GetString();

            if (root.TryGetProperty("paperWidthMm", out var pw))
                jobRequest.PaperWidthMm = pw.GetInt32();
            else if (root.TryGetProperty("PaperWidthMm", out var pw2))
                jobRequest.PaperWidthMm = pw2.GetInt32();

            bool hasVars = root.TryGetProperty("variables", out var v1) || root.TryGetProperty("Variables", out v1);
            if (hasVars && v1.ValueKind == JsonValueKind.Object)
            {
                bool isLegacyFlat = true;
                foreach (var prop in v1.EnumerateObject())
                {
                    if (prop.Value.ValueKind != JsonValueKind.String)
                    {
                        isLegacyFlat = false;
                        break;
                    }
                }

                if (isLegacyFlat)
                {
                    var legacy = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var prop in v1.EnumerateObject())
                        legacy[prop.Name] = prop.Value.GetString() ?? string.Empty;
                    jobRequest.LegacyVariables = legacy;
                }

                var typed = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
                foreach (var prop in v1.EnumerateObject())
                    typed[prop.Name] = prop.Value.Clone();
                jobRequest.Variables = typed;
            }
        }
        catch
        {
            // Fall back to simple deserialization
            try { jobRequest = JsonSerializer.Deserialize<PrintJob>(body, JsonOpts); }
            catch { }
        }

        if (jobRequest == null)
            return null;

        if (File.Exists(_templateFilePath))
        {
            var templateJson = await File.ReadAllTextAsync(_templateFilePath);
            List<TicketElement> elements;
            List<TicketVariable> definedVars = new();
            try
            {
                var layout = JsonSerializer.Deserialize<TicketLayout>(templateJson, JsonOpts);
                elements = layout?.Elements ?? new();
                definedVars = layout?.Variables ?? new();
                if (layout != null && layout.PaperWidthMm > 0)
                    jobRequest.PaperWidthMm = layout.PaperWidthMm;
                if (!string.IsNullOrWhiteSpace(layout?.FontFamily))
                    jobRequest.FontFamily = layout!.FontFamily;
            }
            catch
            {
                elements = JsonSerializer.Deserialize<List<TicketElement>>(templateJson, JsonOpts) ?? new();
            }

            // Resolve image variables to temp files
            foreach (var varDef in definedVars.Where(v => v.Type == VariableType.Image))
            {
                if (jobRequest.Variables.TryGetValue(varDef.Name, out var imgElem) && imgElem.ValueKind == JsonValueKind.String)
                {
                    var rawValue = imgElem.GetString();
                    if (!string.IsNullOrEmpty(rawValue))
                    {
                        var resolved = await ResolveImageVariable(rawValue);
                        if (resolved != null)
                        {
                            var newElem = JsonSerializer.Deserialize<JsonElement>($"\"{resolved.Replace("\\", "\\\\")}\"");
                            jobRequest.Variables[varDef.Name] = newElem;
                        }
                    }
                }
            }

            var values = MergeVariables(definedVars, jobRequest.Variables);
            ApplyVariables(elements, values);
            jobRequest.Elements = elements;
        }

        return jobRequest;
    }

    // --- ESC/POS ---

    private async Task HandleTicketEscPos(HttpListenerRequest request, HttpListenerResponse response, string id)
    {
        var template = ResolveTemplate(id);
        if (template == null)
        {
            response.StatusCode = (int)HttpStatusCode.NotFound;
            await WriteJsonAsync(response, new { error = $"Ticket '{id}' not found" });
            return;
        }

        Dictionary<string, JsonElement>? sent = null;
        if (request.HttpMethod == "POST")
        {
            using var reader = new StreamReader(request.InputStream, request.ContentEncoding ?? Encoding.UTF8);
            var body = await reader.ReadToEndAsync();
            if (!string.IsNullOrWhiteSpace(body))
            {
                try { sent = JsonSerializer.Deserialize<EscPosRequest>(body, JsonOpts)?.Variables; }
                catch { }
            }
        }

        var values = MergeVariables(template.Variables, sent);
        ApplyVariables(template.Elements, values);

        var query = request.QueryString;
        int paperMm = int.TryParse(query["paper"], out var ppw) && ppw > 0
            ? ppw
            : (template.PaperWidthMm > 0 ? template.PaperWidthMm : 80);

        var caps = EscPosEncoder.DefaultCaps(paperMm);
        if (!string.IsNullOrWhiteSpace(query["codepage"])) caps.CodePage = query["codepage"]!;
        if (bool.TryParse(query["cut"], out var cut)) caps.SupportsAutoCut = cut;

        var job = new PrintJob
        {
            PrinterName = template.Name,
            PaperWidthMm = paperMm,
            Elements = template.Elements,
        };

        var bytes = _encodeTicketUseCase.Execute(job, caps);
        await WriteBytesAsync(response, bytes, "application/octet-stream");
    }

    // --- Image variable resolution ---

    /// <summary>
    /// Resolves an image variable value to a local file path.
    /// Handles data: URIs (base64), http(s) URLs, and plain file paths.
    /// </summary>
    private static async Task<string?> ResolveImageVariable(string value)
    {
        try
        {
            if (value.StartsWith("data:image", StringComparison.OrdinalIgnoreCase))
            {
                // data:image/png;base64,iVBOR...
                var commaIdx = value.IndexOf(',');
                if (commaIdx < 0) return null;
                var base64 = value[(commaIdx + 1)..];
                var bytes = Convert.FromBase64String(base64);

                // Detect extension from the mime type
                var ext = ".png";
                var mimeEnd = value.IndexOf(';');
                if (mimeEnd > 0)
                {
                    var mime = value[5..mimeEnd]; // after "data:"
                    if (mime.Contains("jpeg", StringComparison.OrdinalIgnoreCase) || mime.Contains("jpg", StringComparison.OrdinalIgnoreCase))
                        ext = ".jpg";
                    else if (mime.Contains("bmp", StringComparison.OrdinalIgnoreCase))
                        ext = ".bmp";
                    else if (mime.Contains("gif", StringComparison.OrdinalIgnoreCase))
                        ext = ".gif";
                }

                var tempPath = Path.Combine(Path.GetTempPath(), $"pb_img_{Guid.NewGuid():N}{ext}");
                await File.WriteAllBytesAsync(tempPath, bytes);
                return tempPath;
            }

            if (value.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                var bytes = await _httpClient.GetByteArrayAsync(value);
                var ext = Path.GetExtension(new Uri(value).AbsolutePath);
                if (string.IsNullOrEmpty(ext)) ext = ".png";
                var tempPath = Path.Combine(Path.GetTempPath(), $"pb_img_{Guid.NewGuid():N}{ext}");
                await File.WriteAllBytesAsync(tempPath, bytes);
                return tempPath;
            }

            // Plain file path — return as-is
            return value;
        }
        catch
        {
            return null;
        }
    }

    // --- Variable merging ---

    /// <summary>
    /// Merges a template's variable defaults with the values sent in a request.
    /// Handles <see cref="Dictionary{String, JsonElement}"/> input.
    /// Builds a <see cref="Dictionary{String, String}"/> for text replacement of String/Number types only.
    /// For Number variables with a NumberFormat, applies the format.
    /// Array and Image types are skipped (they are handled separately).
    /// </summary>
    private static Dictionary<string, string> MergeVariables(IEnumerable<TicketVariable> defined, IDictionary<string, JsonElement>? sent)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var varDefs = defined.ToDictionary(v => v.Name, v => v, StringComparer.OrdinalIgnoreCase);

        // Start with defaults for String/Number types
        foreach (var v in defined)
        {
            if (string.IsNullOrWhiteSpace(v.Name)) continue;
            if (v.Type == VariableType.Array || v.Type == VariableType.Image) continue;
            values[v.Name] = v.DefaultValue ?? string.Empty;
        }

        if (sent != null)
        {
            foreach (var kvp in sent)
            {
                varDefs.TryGetValue(kvp.Key, out var varDef);
                var varType = varDef?.Type ?? VariableType.String;

                // Skip Array and Image — they are expanded/resolved elsewhere
                if (varType == VariableType.Array || varType == VariableType.Image) continue;

                string textValue = kvp.Value.ValueKind switch
                {
                    JsonValueKind.String => kvp.Value.GetString() ?? string.Empty,
                    JsonValueKind.Number => FormatNumber(kvp.Value, varDef?.NumberFormat),
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    _ => kvp.Value.GetRawText(),
                };

                values[kvp.Key] = textValue;
            }
        }

        return values;
    }

    /// <summary>Formats a JSON number element using an optional .NET format string.</summary>
    private static string FormatNumber(JsonElement elem, string? format)
    {
        if (string.IsNullOrWhiteSpace(format))
            return elem.GetRawText();

        if (elem.TryGetDecimal(out var dec))
            return dec.ToString(format, CultureInfo.InvariantCulture);

        return elem.GetRawText();
    }

    /// <summary>Replaces {{name}} tokens in every text / column cell of the elements in place.</summary>
    private static void ApplyVariables(IEnumerable<TicketElement> elements, IDictionary<string, string> values)
    {
        if (values.Count == 0) return;
        foreach (var elem in elements)
        {
            if (elem.ContentPreview != null)
                foreach (var kvp in values)
                    elem.ContentPreview = elem.ContentPreview.Replace($"{{{{{kvp.Key}}}}}", kvp.Value);
            if (elem.Columns != null)
                foreach (var col in elem.Columns)
                {
                    if (col.Text == null) continue;
                    foreach (var kvp in values)
                        col.Text = col.Text.Replace($"{{{{{kvp.Key}}}}}", kvp.Value);
                }
        }
    }

    // --- Template loading ---

    private TicketProject LoadProject()
    {
        try
        {
            if (File.Exists(TemplatesFilePath))
                return JsonSerializer.Deserialize<TicketProject>(File.ReadAllText(TemplatesFilePath), JsonOpts) ?? new();
        }
        catch { }
        return new TicketProject();
    }

    private TicketTemplate? ResolveTemplate(string id)
    {
        var project = LoadProject();
        if (string.Equals(id, "active", StringComparison.OrdinalIgnoreCase))
            return project.Templates.FirstOrDefault(t => t.Id == project.ActiveId) ?? project.Templates.FirstOrDefault();
        return project.Templates.FirstOrDefault(t => t.Id == id)
            ?? project.Templates.FirstOrDefault(t => string.Equals(t.Name, id, StringComparison.OrdinalIgnoreCase));
    }

    // --- Response writers ---

    private static async Task WriteJsonAsync(HttpListenerResponse response, object content)
    {
        var buffer = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(content));
        response.ContentType = "application/json; charset=utf-8";
        response.ContentLength64 = buffer.Length;
        await response.OutputStream.WriteAsync(buffer, 0, buffer.Length);
        response.Close();
    }

    private static async Task WriteHtmlAsync(HttpListenerResponse response, string html)
    {
        var buffer = Encoding.UTF8.GetBytes(html);
        response.ContentType = "text/html; charset=utf-8";
        response.ContentLength64 = buffer.Length;
        await response.OutputStream.WriteAsync(buffer, 0, buffer.Length);
        response.Close();
    }

    private static async Task WriteBytesAsync(HttpListenerResponse response, byte[] buffer, string contentType)
    {
        response.ContentType = contentType;
        response.ContentLength64 = buffer.Length;
        await response.OutputStream.WriteAsync(buffer, 0, buffer.Length);
        response.Close();
    }

    // --- DTOs ---

    private class ConnectRequest
    {
        public string? PrinterName { get; set; }
    }

    private class EscPosRequest
    {
        public Dictionary<string, JsonElement>? Variables { get; set; }
    }
}
