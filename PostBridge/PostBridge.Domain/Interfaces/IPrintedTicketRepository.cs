using System.Collections.Generic;
using PostBridge.Domain.Entities;

namespace PostBridge.Domain.Interfaces;

public interface IPrintedTicketRepository
{
    void Add(PrintedTicketRecord record);
    IReadOnlyList<PrintedTicketRecord> GetRecent(int max);
    void Clear();
}
