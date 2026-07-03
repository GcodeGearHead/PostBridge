using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using global::PostBridge.Domain.Entities;
using global::PostBridge.Domain.Enums;
using global::PostBridge.Domain.Interfaces;

namespace PostBridge.Infrastructure.Services;

/// <summary>
/// Pillar #2: switch a USB printer between its native driver and WinUSB (WebUSB).
///
/// Enumeration and driver-mode detection use SetupAPI directly (no native deps,
/// no elevation). Installing / restoring the driver edits the Windows driver
/// store, which needs administrator rights, so those operations generate a
/// WinUSB INF and run <c>pnputil</c> through an elevated helper script launched
/// with the <c>runas</c> verb (UAC prompt). On modern Windows the INF must be
/// signed; when it is not, pnputil refuses it and we surface that verbatim.
/// </summary>
public class UsbDriverService : IUsbDriverService
{
    private const string DeviceInterfaceGuid = "{a5dcbf10-6530-11d2-901f-00c04fb951ed}";

    private static readonly string[] ThermalKeywords =
    {
        "thermal", "receipt", "pos", "ticket", "printer", "epson tm", "tm-",
        "star tsp", "tsp", "bixolon", "xprinter", "rongta", "gprinter",
        "zjiang", "munbyn", "sunmi", "sewoo", "citizen",
    };

    public Task<IReadOnlyList<PrinterInfo>> EnumerateUsbPrintersAsync() =>
        Task.Run<IReadOnlyList<PrinterInfo>>(EnumerateUsbPrinters);

    private static IReadOnlyList<PrinterInfo> EnumerateUsbPrinters()
    {
        var result = new List<PrinterInfo>();

        IntPtr devInfo = SetupDiGetClassDevs(IntPtr.Zero, "USB", IntPtr.Zero,
            DIGCF_PRESENT | DIGCF_ALLCLASSES);
        if (devInfo == INVALID_HANDLE_VALUE) return result;

        try
        {
            var data = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>() };
            for (uint i = 0; SetupDiEnumDeviceInfo(devInfo, i, ref data); i++)
            {
                string hardwareId = GetProperty(devInfo, ref data, SPDRP_HARDWAREID);
                var (vid, pid) = ParseVidPid(hardwareId);
                if (vid == 0 || pid == 0) continue;

                string service = GetProperty(devInfo, ref data, SPDRP_SERVICE);
                string desc = GetProperty(devInfo, ref data, SPDRP_FRIENDLYNAME);
                if (string.IsNullOrWhiteSpace(desc))
                    desc = GetProperty(devInfo, ref data, SPDRP_DEVICEDESC);

                var mode = ModeFromService(service);
                bool looksPrinter = mode == DriverMode.WebUsb
                    || service.Equals("usbprint", StringComparison.OrdinalIgnoreCase)
                    || LooksThermal(desc);
                if (!looksPrinter) continue;

                result.Add(new PrinterInfo
                {
                    Id = GetInstanceId(devInfo, ref data),
                    Name = string.IsNullOrWhiteSpace(desc) ? hardwareId : desc,
                    Model = desc,
                    IsOnline = true,
                    IsThermal = LooksThermal(desc),
                    ConnectionType = ConnectionType.Usb,
                    ConnectionTarget = $"USB\\VID_{vid:X4}&PID_{pid:X4}",
                    VendorId = vid,
                    ProductId = pid,
                    DriverMode = mode,
                });
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(devInfo);
        }

        return result;
    }

    public DriverMode GetDriverMode(PrinterInfo printer)
    {
        if (printer == null || printer.ConnectionType != ConnectionType.Usb)
            return DriverMode.Unknown;
        return printer.DriverMode;
    }

    public async Task<DriverOperationResult> InstallWebUsbDriverAsync(PrinterInfo printer)
    {
        if (printer is null || printer.VendorId == 0 || printer.ProductId == 0)
            return new DriverOperationResult { Success = false, Message = "Dispositivo USB no válido." };

        string workDir = Path.Combine(Path.GetTempPath(), "PostBridge", "winusb_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        string infPath = Path.Combine(workDir, "postbridge_winusb.inf");
        await File.WriteAllTextAsync(infPath, BuildWinUsbInf(printer));

        string script =
            $"pnputil /add-driver \"{infPath}\" /install\r\n" +
            "exit /b %errorlevel%\r\n";

        var (code, output) = await RunElevatedBatchAsync(script);
        bool ok = code == 0;
        return new DriverOperationResult
        {
            Success = ok,
            RequiresElevation = code == ELEVATION_DECLINED,
            Message = ok
                ? "WinUSB instalado. La impresora ahora es accesible por WebUSB y no estará disponible para la impresión normal de Windows hasta que restaures el driver."
                : DescribeFailure(code, output),
        };
    }

    public async Task<DriverOperationResult> RestoreNativeDriverAsync(PrinterInfo printer)
    {
        if (printer is null || string.IsNullOrEmpty(printer.Id))
            return new DriverOperationResult { Success = false, Message = "Dispositivo USB no válido." };

        string instanceId = printer.Id.Replace("\"", "");
        string ps =
            "$ErrorActionPreference='Stop';" +
            $"$inf=(Get-PnpDeviceProperty -InstanceId '{instanceId}' -KeyName 'DEVPKEY_Device_DriverInfPath').Data;" +
            "if($inf){ pnputil /delete-driver $inf /uninstall /force };" +
            $"pnputil /restart-device '{instanceId}';" +
            "pnputil /scan-devices;";

        string script = $"powershell -NoProfile -ExecutionPolicy Bypass -Command \"{ps}\"\r\nexit /b %errorlevel%\r\n";

        var (code, output) = await RunElevatedBatchAsync(script);
        bool ok = code == 0;
        return new DriverOperationResult
        {
            Success = ok,
            RequiresElevation = code == ELEVATION_DECLINED,
            Message = ok
                ? "Driver nativo restaurado. La impresora vuelve a estar disponible para Windows."
                : DescribeFailure(code, output),
        };
    }

    private static string BuildWinUsbInf(PrinterInfo printer)
    {
        string hwid = $"USB\\VID_{printer.VendorId:X4}&PID_{printer.ProductId:X4}";
        return $@"; PostBridge - WinUSB binding for WebUSB access
[Version]
Signature   = ""$Windows NT$""
Class       = USBDevice
ClassGUID   = {{88BAE032-5A81-49f0-BC3D-A4FF138216D6}}
Provider    = %ManufacturerName%
CatalogFile = postbridge_winusb.cat
DriverVer   = 06/08/2026,1.0.0.0
PnpLockdown = 1

[Manufacturer]
%ManufacturerName% = Standard,NTamd64,NTarm64

[Standard.NTamd64]
%DeviceName% = USB_Install, {hwid}

[Standard.NTarm64]
%DeviceName% = USB_Install, {hwid}

[USB_Install]
Include = winusb.inf
Needs   = WINUSB.NT

[USB_Install.Services]
Include = winusb.inf
Needs   = WINUSB.NT.Services

[USB_Install.HW]
AddReg = Dev_AddReg

[Dev_AddReg]
HKR,,DeviceInterfaceGUIDs,0x10000,""{DeviceInterfaceGuid}""

[Strings]
ManufacturerName = ""PostBridge""
DeviceName       = ""{Sanitize(printer.Name)} (WebUSB)""
";
    }


    private const int ELEVATION_DECLINED = -2;
    private const int ELEVATION_FAILED = -3;

    private static async Task<(int code, string output)> RunElevatedBatchAsync(string body)
    {
        string dir = Path.Combine(Path.GetTempPath(), "PostBridge");
        Directory.CreateDirectory(dir);
        string outFile = Path.Combine(dir, "drv_" + Guid.NewGuid().ToString("N")[..8] + ".log");
        string cmdFile = Path.Combine(dir, "drv_" + Guid.NewGuid().ToString("N")[..8] + ".cmd");
        string wrapper = "@echo off\r\n" +
                         $"call :work > \"{outFile}\" 2>&1\r\n" +
                         "exit /b %errorlevel%\r\n" +
                         ":work\r\n" + body;
        await File.WriteAllTextAsync(cmdFile, wrapper, new UTF8Encoding(false));

        var psi = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c \"{cmdFile}\"",
            UseShellExecute = true,   
            Verb = "runas",           
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
        };

        try
        {
            using var p = Process.Start(psi);
            if (p == null) return (ELEVATION_FAILED, "No se pudo iniciar el proceso elevado.");
            await p.WaitForExitAsync();
            string output = File.Exists(outFile) ? await File.ReadAllTextAsync(outFile) : string.Empty;
            return (p.ExitCode, output);
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return (ELEVATION_DECLINED, "El usuario canceló la solicitud de permisos de administrador.");
        }
        catch (Exception ex)
        {
            return (ELEVATION_FAILED, ex.Message);
        }
        finally
        {
            try { File.Delete(cmdFile); } catch { }
        }
    }

    private static string DescribeFailure(int code, string output)
    {
        if (code == ELEVATION_DECLINED)
            return "Operación cancelada: se requieren permisos de administrador.";
        if (code == ELEVATION_FAILED)
            return "No se pudo elevar la operación. " + output;

        string trimmed = (output ?? string.Empty).Trim();
        if (trimmed.IndexOf("firma", StringComparison.OrdinalIgnoreCase) >= 0 ||
            trimmed.IndexOf("sign", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            trimmed += "\n\nNota: en Windows moderno el paquete WinUSB debe estar firmado. " +
                       "Para producción, firma el INF mediante el Hardware Dev Center (attestation signing).";
        }
        return string.IsNullOrWhiteSpace(trimmed)
            ? $"pnputil terminó con código {code}."
            : $"pnputil (código {code}):\n{trimmed}";
    }

    private static DriverMode ModeFromService(string service) =>
        service.Equals("WinUSB", StringComparison.OrdinalIgnoreCase)
            ? DriverMode.WebUsb
            : string.IsNullOrWhiteSpace(service) ? DriverMode.Unknown : DriverMode.Native;

    private static bool LooksThermal(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var lower = text.ToLowerInvariant();
        foreach (var kw in ThermalKeywords)
            if (lower.Contains(kw)) return true;
        return false;
    }

    private static (int vid, int pid) ParseVidPid(string hardwareId)
    {
        if (string.IsNullOrEmpty(hardwareId)) return (0, 0);
        var m = Regex.Match(hardwareId, @"VID_([0-9A-Fa-f]{4}).*PID_([0-9A-Fa-f]{4})");
        if (!m.Success) return (0, 0);
        return (Convert.ToInt32(m.Groups[1].Value, 16), Convert.ToInt32(m.Groups[2].Value, 16));
    }

    private static string Sanitize(string s) =>
        string.IsNullOrEmpty(s) ? "Printer" : s.Replace("\"", "'");

    private const int DIGCF_PRESENT = 0x02;
    private const int DIGCF_ALLCLASSES = 0x04;
    private const uint SPDRP_DEVICEDESC = 0x00;
    private const uint SPDRP_HARDWAREID = 0x01;
    private const uint SPDRP_SERVICE = 0x04;
    private const uint SPDRP_FRIENDLYNAME = 0x0C;
    private static readonly IntPtr INVALID_HANDLE_VALUE = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA
    {
        public uint cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    private static string GetProperty(IntPtr devInfo, ref SP_DEVINFO_DATA data, uint prop)
    {
        var buffer = new byte[1024];
        if (SetupDiGetDeviceRegistryProperty(devInfo, ref data, prop, out _, buffer,
                (uint)buffer.Length, out uint reqSize))
        {
            int len = (int)Math.Min(reqSize, (uint)buffer.Length);
            string s = Encoding.Unicode.GetString(buffer, 0, len);
            int nul = s.IndexOf('\0');
            return nul >= 0 ? s[..nul] : s;
        }
        return string.Empty;
    }

    private static string GetInstanceId(IntPtr devInfo, ref SP_DEVINFO_DATA data)
    {
        var sb = new StringBuilder(512);
        if (SetupDiGetDeviceInstanceId(devInfo, ref data, sb, sb.Capacity, out _))
            return sb.ToString();
        return string.Empty;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(IntPtr classGuid, string? enumerator, IntPtr hwndParent, int flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr devInfo, uint memberIndex, ref SP_DEVINFO_DATA data);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceRegistryProperty(IntPtr devInfo, ref SP_DEVINFO_DATA data,
        uint property, out uint propertyRegDataType, byte[] propertyBuffer, uint propertyBufferSize, out uint requiredSize);

    [DllImport("setupapi.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInstanceId(IntPtr devInfo, ref SP_DEVINFO_DATA data,
        StringBuilder deviceInstanceId, int deviceInstanceIdSize, out int requiredSize);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr devInfo);
}
