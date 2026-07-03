using System.Threading;
using System.Threading.Tasks;
using PostBridge.Domain.Entities;

namespace PostBridge.Domain.Interfaces;

/// <summary>Delivers a raw byte stream (typically ESC/POS) to a printer over some transport.</summary>
public interface IPrinterTransport
{
    Task SendRawAsync(byte[] data, CancellationToken ct = default);

    /// <summary>Checks whether the printer is reachable, without printing.</summary>
    Task<bool> ProbeAsync(CancellationToken ct = default);
}

/// <summary>Resolves the right transport for a configured printer's connection type.</summary>
public interface IPrinterTransportFactory
{
    IPrinterTransport Create(ConfiguredPrinter printer);
}
