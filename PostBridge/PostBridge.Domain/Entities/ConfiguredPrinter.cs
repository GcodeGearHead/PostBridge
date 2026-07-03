using PostBridge.Domain.Enums;

namespace PostBridge.Domain.Entities;

/// <summary>
/// A printer the user added manually over a raw transport (network IP:port or a
/// serial COM port). These print via ESC/POS rather than the Windows spooler, so
/// PostBridge supports printers reachable by any medium, not just installed queues.
/// </summary>
public class ConfiguredPrinter
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Network (raw 9100) or Serial (COM). Other values fall back to network.</summary>
    public ConnectionType ConnectionType { get; set; } = ConnectionType.Network;

    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 9100;

    public string ComPort { get; set; } = string.Empty;
    public int BaudRate { get; set; } = 9600;

    public int PaperWidthMm { get; set; } = 80;

    /// <summary>Human-readable transport target, e.g. "192.168.1.50:9100" or "COM3".</summary>
    public string Target => ConnectionType == ConnectionType.Serial ? ComPort : $"{Host}:{Port}";
}
