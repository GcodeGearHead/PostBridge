namespace PostBridge.Domain.Entities;

/// <summary>
/// A recommended configuration for a printer, produced by the auto-config
/// service from what we know about the model. Pillar #1: "autoconfigurar su
/// impresora con la mejor configuración".
/// </summary>
public class PrinterCapabilities
{
    /// <summary>The printer this recommendation was computed for.</summary>
    public string PrinterId { get; set; } = string.Empty;

    /// <summary>Detected / recommended paper width in millimetres (58, 76, 80...).</summary>
    public int PaperWidthMm { get; set; } = 80;

    /// <summary>Printable dots per line at the recommended density (e.g. 576 for 80 mm @ 203 dpi).</summary>
    public int DotsPerLine { get; set; } = 576;

    /// <summary>Print head resolution in dots per inch (usually 203).</summary>
    public int Dpi { get; set; } = 203;

    /// <summary>Whether the model has an automatic paper cutter.</summary>
    public bool SupportsAutoCut { get; set; } = true;

    /// <summary>Whether the model has a cash-drawer kick connector.</summary>
    public bool SupportsCashDrawer { get; set; }

    /// <summary>Recommended ESC/POS code page for accented characters.</summary>
    public string CodePage { get; set; } = "CP858";

    /// <summary>Recommended print density / darkness (0-100, 50 = default).</summary>
    public int Density { get; set; } = 50;

    /// <summary>Recommended print speed (0-100, higher = faster).</summary>
    public int Speed { get; set; } = 80;

    /// <summary>Human-readable confidence note about how this was derived.</summary>
    public string Source { get; set; } = "Valores genéricos";

    /// <summary>How confident the recommendation is (0-100).</summary>
    public int Confidence { get; set; } = 40;
}
