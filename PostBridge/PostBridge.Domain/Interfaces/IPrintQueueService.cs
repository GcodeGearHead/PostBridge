using System.Collections.ObjectModel;
using System.Threading.Tasks;
using PostBridge.Domain.Entities;

namespace PostBridge.Domain.Interfaces;

/// <summary>
/// Pillar #6: a managed print queue. Jobs are enqueued, processed one at a time
/// in the background, and can be retried or cancelled. The <see cref="Items"/>
/// collection is observable so the UI reflects live state.
/// </summary>
public interface IPrintQueueService
{
    ObservableCollection<PrintQueueItem> Items { get; }

    /// <summary>Add a job to the queue and start processing if idle.</summary>
    PrintQueueItem Enqueue(PrintJob job, string title, string source);

    /// <summary>Re-queue a failed or cancelled item.</summary>
    void Retry(PrintQueueItem item);

    /// <summary>Cancel an item that has not started printing yet.</summary>
    void Cancel(PrintQueueItem item);

    /// <summary>Remove finished (completed/cancelled) items from the list.</summary>
    void ClearFinished();
}
