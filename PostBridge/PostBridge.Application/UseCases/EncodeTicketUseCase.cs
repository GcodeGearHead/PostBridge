using global::PostBridge.Domain.Entities;
using global::PostBridge.Domain.Interfaces;

namespace PostBridge.Application.UseCases;

/// <summary>
/// Produces the ESC/POS byte stream for a ticket. Consumed by the bridge's
/// <c>/tickets/{id}/escpos</c> endpoint (which serves the bytes to a browser
/// driving the printer over WebUSB) and, later, by raw transports.
/// </summary>
public class EncodeTicketUseCase
{
    private readonly IEscPosEncoder _encoder;

    public EncodeTicketUseCase(IEscPosEncoder encoder)
    {
        _encoder = encoder;
    }

    public byte[] Execute(PrintJob job, PrinterCapabilities caps) => _encoder.Encode(job, caps);
}
