using PostBridge.Domain.Entities;
using PostBridge.Domain.Enums;
using PostBridge.Domain.Interfaces;

namespace PostBridge.Infrastructure.Transport;

/// <summary>Picks a transport implementation from a configured printer's connection type.</summary>
public sealed class PrinterTransportFactory : IPrinterTransportFactory
{
    public IPrinterTransport Create(ConfiguredPrinter printer) => printer.ConnectionType switch
    {
        ConnectionType.Serial => new SerialRawTransport(printer.ComPort, printer.BaudRate),
        _ => new NetworkRawTransport(printer.Host, printer.Port > 0 ? printer.Port : 9100),
    };
}
