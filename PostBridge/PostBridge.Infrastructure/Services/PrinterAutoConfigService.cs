using System;
using global::PostBridge.Domain.Entities;
using global::PostBridge.Domain.Interfaces;

namespace PostBridge.Infrastructure.Services;

/// <summary>
/// Pillar #1: recommends the best configuration for a printer by matching its
/// name/model against a table of known thermal-printer families. Everything is
/// heuristic and offline — no firmware query — but it gives the user a sensible
/// starting point with a confidence score.
/// </summary>
public class PrinterAutoConfigService : IPrinterAutoConfigService
{
    private record Profile(
        string[] Keywords, int PaperWidthMm, int Dpi, bool AutoCut,
        bool CashDrawer, string CodePage, string Label);

    private static readonly Profile[] Profiles =
    {
        new(new[] { "tm-t88", "tm-t20", "tm-t82", "tm-m30", "epson tm" },
            80, 203, true, true, "CP858", "Epson TM (80 mm)"),
        new(new[] { "tsp143", "tsp654", "tsp700", "star tsp", "star mc" },
            80, 203, true, true, "CP858", "Star TSP (80 mm)"),
        new(new[] { "srp-350", "srp-330", "bixolon" },
            80, 203, true, true, "CP858", "Bixolon SRP (80 mm)"),
        new(new[] { "xp-58", "58mm", "rongta rp58", "zjiang zj-58" },
            58, 203, false, false, "CP437", "Genérica 58 mm"),
        new(new[] { "xp-80", "xprinter", "80mm", "rongta", "gprinter", "munbyn", "zjiang" },
            80, 203, true, true, "CP858", "Genérica 80 mm"),
        new(new[] { "sunmi" },
            58, 203, false, false, "CP858", "Sunmi integrada (58 mm)"),
    };

    public PrinterCapabilities Recommend(PrinterInfo printer)
    {
        var name = (printer?.Name ?? string.Empty).ToLowerInvariant();
        var model = (printer?.Model ?? string.Empty).ToLowerInvariant();
        var haystack = name + " " + model;

        foreach (var p in Profiles)
        {
            foreach (var kw in p.Keywords)
            {
                if (haystack.Contains(kw))
                    return Build(printer!, p, confidence: 85);
            }
        }

        bool is58 = haystack.Contains("58");
        var generic = new Profile(Array.Empty<string>(), is58 ? 58 : 80, 203,
            !is58, false, "CP858", is58 ? "Inferida 58 mm" : "Inferida 80 mm");
        return Build(printer ?? new PrinterInfo(), generic, confidence: 45);
    }

    private static PrinterCapabilities Build(PrinterInfo printer, Profile p, int confidence)
    {
        int dots = p.PaperWidthMm >= 80 ? 576 : p.PaperWidthMm >= 76 ? 512 : 384;

        return new PrinterCapabilities
        {
            PrinterId = printer.Id,
            PaperWidthMm = p.PaperWidthMm,
            DotsPerLine = dots,
            Dpi = p.Dpi,
            SupportsAutoCut = p.AutoCut,
            SupportsCashDrawer = p.CashDrawer,
            CodePage = p.CodePage,
            Density = 50,
            Speed = 80,
            Source = p.Label,
            Confidence = confidence,
        };
    }
}
