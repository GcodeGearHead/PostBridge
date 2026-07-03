using PostBridge.Domain.Entities;

namespace PostBridge.Domain.Interfaces;

/// <summary>
/// Pillar #1: recommends the best configuration for a printer from what is
/// known about its model / name.
/// </summary>
public interface IPrinterAutoConfigService
{
    PrinterCapabilities Recommend(PrinterInfo printer);
}
