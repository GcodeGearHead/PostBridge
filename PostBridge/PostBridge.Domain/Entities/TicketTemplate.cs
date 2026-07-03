using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace PostBridge.Domain.Entities;

/// <summary>A named, reusable ticket layout with its own paper size and elements.</summary>
public class TicketTemplate : INotifyPropertyChanged
{
    public string Id { get; set; } = Guid.NewGuid().ToString();

    private string _name = "Ticket";
    public string Name
    {
        get => _name;
        set { if (_name != value) { _name = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name))); } }
    }

    /// <summary>Thermal paper width in millimetres (typically 58 or 80).</summary>
    public int PaperWidthMm { get; set; } = 80;

    /// <summary>
    /// Typeface applied to the whole ticket (designer preview). Typography is a
    /// ticket-level setting, not per element — every text element renders with this
    /// font. Thermal ESC/POS output uses the printer's built-in font regardless.
    /// </summary>
    public string FontFamily { get; set; } = "Consolas";

    public List<TicketElement> Elements { get; set; } = new();

    /// <summary>Variables this template exposes, inserted as {{Name}} tokens.</summary>
    public List<TicketVariable> Variables { get; set; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>The full set of saved templates plus which one is active.</summary>
public class TicketProject
{
    public string ActiveId { get; set; } = string.Empty;
    public List<TicketTemplate> Templates { get; set; } = new();
}

/// <summary>
/// The flattened active layout written to ticket_layout.json and consumed by the
/// HTTP bridge when printing.
/// </summary>
public class TicketLayout
{
    public int PaperWidthMm { get; set; } = 80;

    /// <summary>Ticket-level typeface (designer preview only). See <see cref="TicketTemplate.FontFamily"/>.</summary>
    public string FontFamily { get; set; } = "Consolas";

    public List<TicketElement> Elements { get; set; } = new();

    /// <summary>Variable definitions (with defaults) for the active layout.</summary>
    public List<TicketVariable> Variables { get; set; } = new();
}
