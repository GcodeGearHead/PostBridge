using System;

namespace PostBridge.Domain.Entities;

public class PrintedTicketRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string PrinterName { get; set; } = string.Empty;
    public string TicketId { get; set; } = string.Empty;
    public string TicketName { get; set; } = string.Empty;
    public int PaperWidthMm { get; set; }
    public bool Success { get; set; }
    public string Source { get; set; } = string.Empty;
    public string ErrorMessage { get; set; } = string.Empty;
    public string VariablesJson { get; set; } = string.Empty;

    public string StatusDisplay => Success ? "OK" : "Error";
}
