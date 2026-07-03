using PostBridge.Domain.Entities;

namespace PostBridge.Domain.Interfaces;

/// <summary>
/// Turns a ticket (the same <see cref="PrintJob"/> model the GDI printer consumes)
/// into a raw ESC/POS byte stream. This is the single place ticket-design logic is
/// encoded for raw transports, so both modes stay consistent:
/// <list type="bullet">
/// <item>WebUSB — the browser GETs these bytes and writes them straight to the device.</item>
/// <item>Bridge raw — the bridge sends them over a spooler/network transport.</item>
/// </list>
/// </summary>
public interface IEscPosEncoder
{
    /// <summary>
    /// Encodes <paramref name="job"/>'s elements into ESC/POS, using
    /// <paramref name="caps"/> for paper width / dot count, code page and cut support.
    /// </summary>
    byte[] Encode(PrintJob job, PrinterCapabilities caps);
}
