namespace PostBridge.Domain.Enums;

/// <summary>Lifecycle of a job inside the print queue.</summary>
public enum PrintJobStatus
{
    /// <summary>Waiting in the queue to be sent to the printer.</summary>
    Queued = 0,

    /// <summary>Currently being sent to the printer.</summary>
    Printing = 1,

    /// <summary>Sent successfully.</summary>
    Completed = 2,

    /// <summary>Failed; may be retried.</summary>
    Failed = 3,

    /// <summary>Cancelled by the user before it printed.</summary>
    Cancelled = 4,
}
