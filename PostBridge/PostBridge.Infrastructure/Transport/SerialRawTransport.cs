using System;
using System.IO.Ports;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PostBridge.Domain.Interfaces;

namespace PostBridge.Infrastructure.Transport;

/// <summary>Sends raw bytes to a printer attached to a serial (COM) port.</summary>
public sealed class SerialRawTransport : IPrinterTransport
{
    private readonly string _portName;
    private readonly int _baudRate;

    public SerialRawTransport(string portName, int baudRate)
    {
        _portName = portName;
        _baudRate = baudRate > 0 ? baudRate : 9600;
    }

    public Task SendRawAsync(byte[] data, CancellationToken ct = default)
    {
        using var port = new SerialPort(_portName, _baudRate);
        port.Open();
        port.Write(data, 0, data.Length);
        port.BaseStream.Flush();
        return Task.CompletedTask;
    }

    public Task<bool> ProbeAsync(CancellationToken ct = default)
    {
        try
        {
            bool present = SerialPort.GetPortNames()
                .Contains(_portName, StringComparer.OrdinalIgnoreCase);
            return Task.FromResult(present);
        }
        catch
        {
            return Task.FromResult(false);
        }
    }

    /// <summary>Lists the serial ports currently present on the machine.</summary>
    public static string[] AvailablePorts()
    {
        try { return SerialPort.GetPortNames(); }
        catch { return Array.Empty<string>(); }
    }
}
