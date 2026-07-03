using System.Collections.Generic;
using PostBridge.Domain.Entities;

namespace PostBridge.Domain.Interfaces;

public interface IRequestLogRepository
{
    void Add(RequestLogEntry entry);
    IReadOnlyList<RequestLogEntry> GetRecent(int max);
    void Clear();
}
