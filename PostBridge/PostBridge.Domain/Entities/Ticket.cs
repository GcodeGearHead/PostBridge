namespace PostBridge.Domain.Entities;

public class Ticket
{
    public string Header { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string Footer { get; set; } = string.Empty;

    public string BuildFullContent()
    {
        return $"{Header}\n\n{Body}\n\n{Footer}";
    }
}
