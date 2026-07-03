using System.Collections.Generic;
using System.Threading.Tasks;
using PostBridge.Domain.Entities;
using PostBridge.Domain.Enums;

namespace PostBridge.Domain.Interfaces;

/// <summary>Result of a driver-swap operation.</summary>
public class DriverOperationResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;

    /// <summary>True when the operation needs to be retried with elevation.</summary>
    public bool RequiresElevation { get; set; }
}

/// <summary>
/// Pillar #2: switch a USB printer between its native Windows driver and a
/// WinUSB driver that exposes it to the browser's WebUSB API, and back.
/// </summary>
public interface IUsbDriverService
{
    /// <summary>Enumerate connected USB devices that look like printers.</summary>
    Task<IReadOnlyList<PrinterInfo>> EnumerateUsbPrintersAsync();

    /// <summary>Determine which driver is currently bound to a device.</summary>
    DriverMode GetDriverMode(PrinterInfo printer);

    /// <summary>Bind WinUSB to the device so WebUSB can claim it (needs admin).</summary>
    Task<DriverOperationResult> InstallWebUsbDriverAsync(PrinterInfo printer);

    /// <summary>Remove the WinUSB binding so the native driver reclaims it (needs admin).</summary>
    Task<DriverOperationResult> RestoreNativeDriverAsync(PrinterInfo printer);
}
