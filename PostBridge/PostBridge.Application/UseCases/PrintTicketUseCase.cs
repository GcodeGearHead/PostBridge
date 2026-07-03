using System;
using System.Text.Json;
using System.Threading.Tasks;
using global::PostBridge.Domain.Entities;
using global::PostBridge.Domain.Interfaces;

namespace PostBridge.Application.UseCases;

public class PrintTicketUseCase
{
    private readonly IPrinterService _printerService;
    private readonly IPrintedTicketRepository? _ticketRepo;

    public PrintTicketUseCase(IPrinterService printerService, IPrintedTicketRepository? ticketRepo = null)
    {
        _printerService = printerService;
        _ticketRepo = ticketRepo;
    }

    public async Task<bool> ExecuteAsync(PrintJob job, string source = "")
    {
        bool ok = await _printerService.PrintTicketAsync(job);

        if (_ticketRepo != null)
        {
            try
            {
                _ticketRepo.Add(new PrintedTicketRecord
                {
                    Id = job.Id.ToString(),
                    Timestamp = DateTime.Now,
                    PrinterName = job.PrinterName ?? string.Empty,
                    TicketId = job.TicketId ?? string.Empty,
                    PaperWidthMm = job.PaperWidthMm,
                    Success = ok,
                    Source = source,
                    ErrorMessage = job.ErrorMessage ?? string.Empty,
                    VariablesJson = SerializeVariables(job),
                });
            }
            catch { }
        }

        return ok;
    }

    private static string SerializeVariables(PrintJob job)
    {
        try
        {
            if (job.Variables is { Count: > 0 })
                return JsonSerializer.Serialize(job.Variables);
            if (job.LegacyVariables is { Count: > 0 })
                return JsonSerializer.Serialize(job.LegacyVariables);
        }
        catch { }
        return string.Empty;
    }
}
