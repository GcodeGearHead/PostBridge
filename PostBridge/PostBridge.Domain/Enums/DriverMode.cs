namespace PostBridge.Domain.Enums;

/// <summary>
/// Which kernel driver is currently bound to a USB printer. PostBridge can swap
/// a printer between its native Windows driver and a WinUSB driver so a browser
/// can drive it directly through the WebUSB API.
/// </summary>
public enum DriverMode
{
    /// <summary>The driver bound to the device could not be determined.</summary>
    Unknown = 0,

    /// <summary>The original vendor / usbprint driver (normal Windows printing).</summary>
    Native = 1,

    /// <summary>WinUSB is bound, exposing the device to WebUSB / libusb.</summary>
    WebUsb = 2,
}
