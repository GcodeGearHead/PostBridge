namespace PostBridge.Domain.Enums;

/// <summary>
/// How a printer is reached. PostBridge can manage printers across several
/// transports, not just the ones installed as Windows print queues.
/// </summary>
public enum ConnectionType
{
    /// <summary>Installed as a Windows print queue (System.Drawing.Printing).</summary>
    System = 0,

    /// <summary>Directly attached over USB (raw / WinUSB).</summary>
    Usb = 1,

    /// <summary>Reached over the network by IP and port (raw 9100 / LPR).</summary>
    Network = 2,

    /// <summary>Attached to a serial (COM) port.</summary>
    Serial = 3,

    /// <summary>Paired over Bluetooth (SPP).</summary>
    Bluetooth = 4,
}
