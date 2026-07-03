using PostBridge.Domain.Enums;

namespace PostBridge.Domain.Entities;

public class PrinterInfo
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsOnline { get; set; }
    public bool IsThermal { get; set; }

    /// <summary>How this printer is reached. Defaults to a Windows print queue.</summary>
    public ConnectionType ConnectionType { get; set; } = ConnectionType.System;

    /// <summary>
    /// Transport-specific address: the Windows queue name, an "ip:port",
    /// a "COM3" serial port, or a "USB\VID_xxxx&amp;PID_yyyy" hardware id.
    /// </summary>
    public string ConnectionTarget { get; set; } = string.Empty;

    /// <summary>Best-effort model / friendly description.</summary>
    public string Model { get; set; } = string.Empty;

    /// <summary>USB vendor id (e.g. 0x04B8 for Epson), 0 if unknown.</summary>
    public int VendorId { get; set; }

    /// <summary>USB product id, 0 if unknown.</summary>
    public int ProductId { get; set; }

    /// <summary>Which kernel driver is bound (only meaningful for USB devices).</summary>
    public DriverMode DriverMode { get; set; } = DriverMode.Unknown;

    /// <summary>USB hardware id as "VID_04B8&amp;PID_0202", or empty for non-USB.</summary>
    public string HardwareId =>
        VendorId > 0 && ProductId > 0
            ? $"VID_{VendorId:X4}&PID_{ProductId:X4}"
            : string.Empty;
}
