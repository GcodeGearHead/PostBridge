using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::PostBridge.Application.UseCases;
using global::PostBridge.Domain.Entities;
using global::PostBridge.Domain.Enums;
using global::PostBridge.Domain.Interfaces;

namespace PostBridge.Infrastructure.Services;

/// <summary>
/// Pillar #6: a single-worker print queue. Jobs are processed one at a time on a
/// background loop; the <see cref="Items"/> collection and each item's state are
/// mutated through a UI dispatcher so XAML bindings update on the right thread.
/// </summary>
public class PrintQueueService : IPrintQueueService
{
    private readonly PrintTicketUseCase _printUseCase;
    private readonly Action<Action> _dispatch;

    private readonly object _gate = new();
    private readonly Queue<PrintQueueItem> _pending = new();
    private bool _workerRunning;

    /// <summary>Max automatic attempts before an item is left in the Failed state.</summary>
    public int MaxAttempts { get; set; } = 1;

    public ObservableCollection<PrintQueueItem> Items { get; } = new();

    /// <param name="dispatch">Marshals an action onto the UI thread (DispatcherQueue).</param>
    public PrintQueueService(PrintTicketUseCase printUseCase, Action<Action> dispatch)
    {
        _printUseCase = printUseCase;
        _dispatch = dispatch;
    }

    public PrintQueueItem Enqueue(PrintJob job, string title, string source)
    {
        var item = new PrintQueueItem
        {
            Job = job,
            Title = title,
            Source = source,
            Status = PrintJobStatus.Queued,
        };

        _dispatch(() => Items.Insert(0, item));

        lock (_gate)
        {
            _pending.Enqueue(item);
            EnsureWorker();
        }
        return item;
    }

    public void Retry(PrintQueueItem item)
    {
        if (item == null || !item.CanRetry) return;
        _dispatch(() =>
        {
            item.Error = null;
            item.Status = PrintJobStatus.Queued;
        });
        lock (_gate)
        {
            _pending.Enqueue(item);
            EnsureWorker();
        }
    }

    public void Cancel(PrintQueueItem item)
    {
        if (item == null) return;
        lock (_gate)
        {
            if (item.Status != PrintJobStatus.Queued) return;
        }
        _dispatch(() => item.Status = PrintJobStatus.Cancelled);
    }

    public void ClearFinished()
    {
        _dispatch(() =>
        {
            foreach (var done in Items.Where(i => !i.IsActive).ToList())
                Items.Remove(done);
        });
    }

    private void EnsureWorker()
    {
        if (_workerRunning) return;
        _workerRunning = true;
        Task.Run(ProcessLoopAsync);
    }

    private async Task ProcessLoopAsync()
    {
        while (true)
        {
            PrintQueueItem? item;
            lock (_gate)
            {
                if (_pending.Count == 0) { _workerRunning = false; return; }
                item = _pending.Dequeue();
            }

            if (item.Status == PrintJobStatus.Cancelled) continue;

            _dispatch(() => { item.Status = PrintJobStatus.Printing; item.Attempts++; });

            bool ok;
            string? error = null;
            try
            {
                ok = await _printUseCase.ExecuteAsync(item.Job);
                if (!ok) error = item.Job.ErrorMessage ?? "La impresora rechazó el trabajo.";
            }
            catch (Exception ex)
            {
                ok = false;
                error = ex.Message;
            }

            if (ok)
            {
                _dispatch(() => item.Status = PrintJobStatus.Completed);
            }
            else if (item.Attempts < MaxAttempts)
            {
                _dispatch(() => { item.Error = error; item.Status = PrintJobStatus.Queued; });
                lock (_gate) { _pending.Enqueue(item); }
            }
            else
            {
                _dispatch(() => { item.Error = error; item.Status = PrintJobStatus.Failed; });
            }
        }
    }
}
