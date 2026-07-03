using System.Collections.Generic;
using System.Threading.Tasks;
using PostBridge.Domain.Entities;

namespace PostBridge.Domain.Interfaces;

public interface IPrinterService
{
    Task<IEnumerable<PrinterInfo>> GetPrintersAsync();
    Task<bool> PrintTicketAsync(PrintJob job);
}
