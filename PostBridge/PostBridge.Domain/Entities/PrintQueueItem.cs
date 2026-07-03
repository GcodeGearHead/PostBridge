using System;
using System.Collections.Generic;
using System.ComponentModel;
using PostBridge.Domain.Enums;

namespace PostBridge.Domain.Entities;

/// <summary>
/// One entry in the print queue (pillar #6: "gestión de colas de impresión").
/// Wraps a <see cref="PrintJob"/> with queue lifecycle state and observable
/// properties so the UI updates live.
/// </summary>
public class PrintQueueItem : INotifyPropertyChanged
{
    public string Id { get; set; } = Guid.NewGuid().ToString();

    /// <summary>The job to print.</summary>
    public PrintJob Job { get; set; } = new();

    /// <summary>Short label shown in the queue list (template / origin).</summary>
    public string Title { get; set; } = "Ticket";

    /// <summary>Where the job came from: "Manual", "API", "Reintento"...</summary>
    public string Source { get; set; } = "Manual";

    public DateTime CreatedAt { get; set; } = DateTime.Now;

    private PrintJobStatus _status = PrintJobStatus.Queued;
    public PrintJobStatus Status
    {
        get => _status;
        set
        {
            if (_status != value)
            {
                _status = value;
                OnPropertyChanged(nameof(Status));
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(IsActive));
                OnPropertyChanged(nameof(CanRetry));
                OnPropertyChanged(nameof(CanCancel));
            }
        }
    }

    private int _attempts;
    public int Attempts
    {
        get => _attempts;
        set { if (_attempts != value) { _attempts = value; OnPropertyChanged(nameof(Attempts)); } }
    }

    private string? _error;
    public string? Error
    {
        get => _error;
        set { if (_error != value) { _error = value; OnPropertyChanged(nameof(Error)); OnPropertyChanged(nameof(HasError)); } }
    }

    public string PrinterName => Job.PrinterName;

    public string StatusText => Status switch
    {
        PrintJobStatus.Queued => "En cola",
        PrintJobStatus.Printing => "Imprimiendo",
        PrintJobStatus.Completed => "Completado",
        PrintJobStatus.Failed => "Error",
        PrintJobStatus.Cancelled => "Cancelado",
        _ => Status.ToString(),
    };

    public bool IsActive => Status is PrintJobStatus.Queued or PrintJobStatus.Printing;
    public bool CanRetry => Status is PrintJobStatus.Failed or PrintJobStatus.Cancelled;
    public bool CanCancel => Status == PrintJobStatus.Queued;
    public bool HasError => !string.IsNullOrEmpty(Error);

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
