using System.Collections.Generic;
using System.Threading.Tasks;
using global::PostBridge.Domain.Entities;
using global::PostBridge.Domain.Interfaces;

namespace PostBridge.Application.UseCases;

public class GetPrintersUseCase
{
    private readonly IPrinterService _printerService;

    public GetPrintersUseCase(IPrinterService printerService)
    {
        _printerService = printerService;
    }

    public async Task<IEnumerable<PrinterInfo>> ExecuteAsync()
    {
        return await _printerService.GetPrintersAsync();
    }
}
