using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace PostBridge.Domain.Entities;

/// <summary>
/// A connection token issued to a client application. The bridge validates it on
/// every request via the <c>X-Bridge-Token</c> header. Tokens can be generated,
/// revoked, and regenerated from the UI; the bridge tracks per-token usage stats
/// so the operator can see which clients are active.
/// </summary>
public class ConnectionToken : INotifyPropertyChanged
{
    /// <summary>Internal identifier (GUID).</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString();

    private string _label = string.Empty;
    /// <summary>Human-friendly label, e.g. "Sistema POS Principal".</summary>
    public string Label
    {
        get => _label;
        set { if (_label != value) { _label = value; OnPropertyChanged(nameof(Label)); } }
    }

    /// <summary>
    /// The secret value the client sends in <c>X-Bridge-Token</c>.
    /// Format: <c>pb_live_XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX</c>.
    /// </summary>
    public string Token { get; set; } = GenerateTokenValue();

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    private DateTime? _lastUsedAt;
    /// <summary>UTC timestamp of the most recent request with this token.</summary>
    public DateTime? LastUsedAt
    {
        get => _lastUsedAt;
        set { if (_lastUsedAt != value) { _lastUsedAt = value; OnPropertyChanged(nameof(LastUsedAt)); OnPropertyChanged(nameof(LastUsedDisplay)); } }
    }

    private string _lastClientIp = string.Empty;
    /// <summary>IP address of the most recent client that used this token.</summary>
    public string LastClientIp
    {
        get => _lastClientIp;
        set { if (_lastClientIp != value) { _lastClientIp = value; OnPropertyChanged(nameof(LastClientIp)); } }
    }

    private long _requestCount;
    /// <summary>Total number of requests made with this token since creation.</summary>
    public long RequestCount
    {
        get => _requestCount;
        set { if (_requestCount != value) { _requestCount = value; OnPropertyChanged(nameof(RequestCount)); } }
    }

    private bool _isActive = true;
    /// <summary>Whether this token is currently valid. Revoking sets this to false.</summary>
    public bool IsActive
    {
        get => _isActive;
        set { if (_isActive != value) { _isActive = value; OnPropertyChanged(nameof(IsActive)); OnPropertyChanged(nameof(StatusDisplay)); } }
    }

    /// <summary>Optional IP allow-list. Empty means any IP is accepted.</summary>
    public List<string> AllowedIps { get; set; } = new();

    // --- Display helpers (for the UI) ---

    [System.Text.Json.Serialization.JsonIgnore]
    public string StatusDisplay => IsActive ? "Activo" : "Revocado";

    [System.Text.Json.Serialization.JsonIgnore]
    public string LastUsedDisplay => LastUsedAt.HasValue
        ? LastUsedAt.Value.ToLocalTime().ToString("g")
        : "Nunca";

    [System.Text.Json.Serialization.JsonIgnore]
    public string TokenPreview => Token.Length > 16
        ? Token[..16] + "••••••••"
        : Token;

    // --- Token generation ---

    /// <summary>Generates a new token value with the <c>pb_live_</c> prefix.</summary>
    public static string GenerateTokenValue()
    {
        var bytes = new byte[24];
        using var rng = System.Security.Cryptography.RandomNumberGenerator.Create();
        rng.GetBytes(bytes);
        return "pb_live_" + Convert.ToBase64String(bytes)
            .Replace("+", "")
            .Replace("/", "")
            .Replace("=", "");
    }

    /// <summary>Regenerates this token, invalidating the old value.</summary>
    public void Regenerate()
    {
        Token = GenerateTokenValue();
        CreatedAt = DateTime.UtcNow;
        RequestCount = 0;
        LastUsedAt = null;
        LastClientIp = string.Empty;
        OnPropertyChanged(nameof(Token));
        OnPropertyChanged(nameof(TokenPreview));
        OnPropertyChanged(nameof(CreatedAt));
        OnPropertyChanged(nameof(RequestCount));
        OnPropertyChanged(nameof(LastUsedAt));
        OnPropertyChanged(nameof(LastUsedDisplay));
        OnPropertyChanged(nameof(LastClientIp));
    }

    /// <summary>Records a successful use of this token from the given IP.</summary>
    public void RecordUsage(string clientIp)
    {
        LastUsedAt = DateTime.UtcNow;
        LastClientIp = clientIp;
        RequestCount++;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}
