using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Printing;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using global::PostBridge.Domain.Entities;
using global::PostBridge.Domain.Interfaces;
using global::PostBridge.Infrastructure.EscPos;

namespace PostBridge.Infrastructure.Services;

public class PrinterService : IPrinterService
{
    private readonly IEscPosEncoder? _encoder;
    private readonly IPrinterTransportFactory? _transports;
    private readonly Func<IEnumerable<ConfiguredPrinter>>? _configuredProvider;

    /// <summary>GDI-only printing (installed Windows queues).</summary>
    public PrinterService() { }

    /// <summary>Adds raw ESC/POS printing over network/serial transports for configured printers.</summary>
    public PrinterService(
        IEscPosEncoder encoder,
        IPrinterTransportFactory transports,
        Func<IEnumerable<ConfiguredPrinter>> configuredProvider)
    {
        _encoder = encoder;
        _transports = transports;
        _configuredProvider = configuredProvider;
    }

    private IEnumerable<ConfiguredPrinter> Configured() =>
        _configuredProvider?.Invoke() ?? Enumerable.Empty<ConfiguredPrinter>();

    public Task<IEnumerable<PrinterInfo>> GetPrintersAsync()
    {
        return Task.Run<IEnumerable<PrinterInfo>>(() =>
        {
            var printers = new List<PrinterInfo>();
            try
            {
                foreach (string printer in PrinterSettings.InstalledPrinters)
                {
                    printers.Add(new PrinterInfo
                    {
                        Id = printer,
                        Name = printer,
                        IsOnline = true,
                        IsThermal = LooksThermal(printer)
                    });
                }
            }
            catch (Exception)
            {
            }

            // Printers reached over raw transports (network / serial) added by the user.
            foreach (var cfg in Configured())
            {
                if (string.IsNullOrWhiteSpace(cfg.Name)) continue;
                printers.Add(new PrinterInfo
                {
                    Id = cfg.Name,
                    Name = cfg.Name,
                    IsOnline = true,
                    IsThermal = true,
                    ConnectionType = cfg.ConnectionType,
                    ConnectionTarget = cfg.Target,
                });
            }

            return printers;
        });
    }

    private static readonly string[] ThermalKeywords =
    {
        "thermal", "receipt", "pos", "ticket", "58mm", "80mm", "76mm",
        "epson tm", "tm-", "star tsp", "tsp", "bixolon", "xprinter", "rongta",
        "gprinter", "zjiang", "munbyn", "sunmi", "sewoo", "citizen ct",
    };

    private static bool LooksThermal(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var lower = name.ToLowerInvariant();
        foreach (var keyword in ThermalKeywords)
        {
            if (lower.Contains(keyword)) return true;
        }
        return false;
    }

    /// <summary>
    /// Draws a bitmap horizontally centered on the ticket, scaled to fit within
    /// <paramref name="maxWidth"/> while preserving aspect ratio. Returns the vertical
    /// space consumed (including a small bottom gap).
    /// </summary>
    private static float DrawCentered(Graphics g, Bitmap bmp, float paperWidth, float currentY, float maxWidth)
    {
        float scale = bmp.Width > maxWidth ? maxWidth / bmp.Width : 1f;
        float w = bmp.Width * scale;
        float h = bmp.Height * scale;
        float x = (paperWidth - w) / 2f;
        g.DrawImage(bmp, x, currentY, w, h);
        return h + 10;
    }

    /// <summary>
    /// Draws a bitmap centered, scaled up or down so its width equals
    /// <paramref name="targetWidth"/> (capped to the paper width). Returns the
    /// vertical space consumed.
    /// </summary>
    private static float DrawScaledToWidth(Graphics g, Bitmap bmp, float paperWidth, float currentY, float targetWidth)
    {
        float w = Math.Min(targetWidth, paperWidth);
        float h = bmp.Height * (w / bmp.Width);
        float x = (paperWidth - w) / 2f;
        g.DrawImage(bmp, x, currentY, w, h);
        return h + 10;
    }

    public async Task<bool> PrintTicketAsync(PrintJob job)
    {
        var cfg = Configured().FirstOrDefault(c =>
            string.Equals(c.Name, job.PrinterName, StringComparison.OrdinalIgnoreCase));
        if (cfg != null && _encoder != null && _transports != null)
            return await PrintRawAsync(job, cfg);

        return await Task.Run(() => PrintViaGdi(job));
    }

    /// <summary>Encodes the ticket to ESC/POS and ships it over the printer's raw transport.</summary>
    private async Task<bool> PrintRawAsync(PrintJob job, ConfiguredPrinter cfg)
    {
        try
        {
            var caps = EscPosEncoder.DefaultCaps(cfg.PaperWidthMm > 0 ? cfg.PaperWidthMm : job.PaperWidthMm);
            byte[] data = _encoder!.Encode(job, caps);
            await _transports!.Create(cfg).SendRawAsync(data);
            job.IsCompleted = true;
            return true;
        }
        catch (Exception ex)
        {
            job.ErrorMessage = ex.Message;
            job.IsCompleted = false;
            return false;
        }
    }

    /// <summary>
    /// Draws a dynamic ArrayTable element via GDI: an optional header row followed
    /// by one row per object in the bound array variable, using the element's
    /// column definitions. Mirrors the ESC/POS <c>EncodeArrayTable</c> so both
    /// print paths render the same table. Returns the new vertical cursor.
    /// </summary>
    private static float DrawArrayTable(Graphics g, TicketElement elem, PrintJob job, float paperWidth, float currentY, Brush brush, string fontFamily)
    {
        var rows = job.GetVariableArray(elem.ArrayVariableName);
        if (rows == null || rows.Count == 0) return currentY;

        var colDefs = elem.ArrayColumns?.ToList();
        if (colDefs == null || colDefs.Count == 0) return currentY;

        // Header row + underline.
        if (elem.ShowArrayHeader)
        {
            var header = colDefs.Select(cd => (
                text: string.IsNullOrEmpty(cd.Header) ? cd.PropertyName : cd.Header,
                weight: cd.Width > 0 ? cd.Width : 1,
                alignment: cd.TextAlignment,
                bold: true,
                italic: false,
                fontSize: cd.FontSize)).ToList();
            currentY = DrawCellRow(g, header, paperWidth, currentY, brush, fontFamily);

            using var pen = new Pen(Color.Black, 1) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
            g.DrawLine(pen, 0, currentY + 2, paperWidth, currentY + 2);
            currentY += 8;
        }

        // Data rows.
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var cells = colDefs.Select(cd =>
            {
                string cellText = row.TryGetValue(cd.PropertyName, out var val)
                    ? FormatCellValue(val, cd.Format)
                    : string.Empty;
                return (
                    text: cellText,
                    weight: cd.Width > 0 ? cd.Width : 1,
                    alignment: cd.TextAlignment,
                    bold: cd.IsBold,
                    italic: cd.IsItalic,
                    fontSize: cd.FontSize);
            }).ToList();
            currentY = DrawCellRow(g, cells, paperWidth, currentY, brush, fontFamily);

            if (i < rows.Count - 1)
            {
                if (elem.ArraySeparatorStyle == "Line")
                {
                    using var pen = new Pen(Color.Black, 1) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
                    g.DrawLine(pen, 0, currentY + 2, paperWidth, currentY + 2);
                    currentY += 8;
                }
                else if (elem.ArraySeparatorStyle == "Space")
                {
                    currentY += 8;
                }
            }
        }

        return currentY;
    }

    /// <summary>Draws one weighted row of cells across the paper width; returns the new cursor.</summary>
    private static float DrawCellRow(Graphics g, List<(string text, int weight, string alignment, bool bold, bool italic, int fontSize)> cells, float paperWidth, float currentY, Brush brush, string fontFamily)
    {
        int totalWeight = cells.Sum(c => c.weight > 0 ? c.weight : 1);
        if (totalWeight <= 0) totalWeight = cells.Count;

        float x = 0;
        float maxHeight = 0;
        foreach (var cell in cells)
        {
            int w = cell.weight > 0 ? cell.weight : 1;
            float colWidth = paperWidth * w / totalWeight;

            var style = (cell.bold ? FontStyle.Bold : FontStyle.Regular) | (cell.italic ? FontStyle.Italic : FontStyle.Regular);
            using var font = new Font(fontFamily, cell.fontSize > 0 ? cell.fontSize : 10, style);
            var format = new StringFormat
            {
                Alignment = cell.alignment switch
                {
                    "Center" => StringAlignment.Center,
                    "Right" => StringAlignment.Far,
                    _ => StringAlignment.Near,
                }
            };

            string text = cell.text ?? string.Empty;
            g.DrawString(text, font, brush, new RectangleF(x, currentY, colWidth, 1000), format);

            var size = g.MeasureString(text, font, (int)colWidth, format);
            if (size.Height > maxHeight) maxHeight = size.Height;
            x += colWidth;
        }
        return currentY + maxHeight + 5;
    }

    /// <summary>Formats a JSON cell value, applying an optional numeric format (e.g. "N2").</summary>
    private static string FormatCellValue(JsonElement val, string? format)
    {
        if (val.ValueKind == JsonValueKind.Number && !string.IsNullOrEmpty(format))
        {
            try { return val.GetDecimal().ToString(format, CultureInfo.InvariantCulture); }
            catch { return val.GetRawText(); }
        }
        return val.ValueKind switch
        {
            JsonValueKind.String => val.GetString() ?? string.Empty,
            JsonValueKind.Number => val.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => val.GetRawText(),
        };
    }

    private bool PrintViaGdi(PrintJob job)
    {
        {
            try
            {
                using var printDocument = new PrintDocument();
                printDocument.PrinterSettings.PrinterName = job.PrinterName;

                if (!printDocument.PrinterSettings.IsValid)
                {
                    job.ErrorMessage = $"Printer '{job.PrinterName}' was not found.";
                    job.IsCompleted = false;
                    return false;
                }

                // Draw edge-to-edge: receipt printers have no real margins, and the
                // default 1-inch page margins would push content into a narrow column.
                printDocument.OriginAtMargins = false;
                printDocument.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);

                printDocument.PrintPage += (sender, e) =>
                {
                    if (e.Graphics is null) return;

                    float currentY = 0;

                    // Fill the printer's actual printable width instead of a fixed mm
                    // estimate — otherwise content prints at the wrong proportion (e.g.
                    // half the roll) when the driver's paper/DPI differs from the guess.
                    int paperMm = job.PaperWidthMm > 0 ? job.PaperWidthMm : 80;
                    float fallbackWidth = (float)(paperMm / 25.4 * 100 * 0.92);
                    float printable = e.PageSettings.PrintableArea.Width; // 1/100 inch
                    float paperWidth = printable > 20f ? printable : fallbackWidth;

                    // Ticket-level typeface (falls back to Arial for GDI rendering).
                    string fontFamily = string.IsNullOrWhiteSpace(job.FontFamily) ? "Arial" : job.FontFamily!;

                    using var brush = new SolidBrush(Color.Black);

                    if (job.Elements != null)
                    {
                        foreach (var elem in job.Elements)
                        {
                            if (elem.IsTextElement)
                            {
                                int size = elem.FontSize > 0 ? elem.FontSize : 10;
                                FontStyle style = elem.IsBold ? FontStyle.Bold : FontStyle.Regular;
                                using var textFont = new Font(fontFamily, size, style);

                                StringFormat format = new StringFormat();
                                if (elem.TextAlignment == "Center") format.Alignment = StringAlignment.Center;
                                else if (elem.TextAlignment == "Right") format.Alignment = StringAlignment.Far;
                                else format.Alignment = StringAlignment.Near;

                                string textToPrint = elem.ContentPreview ?? "";

                                var layoutRect = new RectangleF(0, currentY, paperWidth, 1000);
                                e.Graphics.DrawString(textToPrint, textFont, brush, layoutRect, format);

                                var sizeF = e.Graphics.MeasureString(textToPrint, textFont, (int)paperWidth, format);
                                currentY += sizeF.Height + 5;
                            }
                            else if (elem.IsColumnsElement && elem.Columns is { Count: > 0 })
                            {
                                int totalWeight = 0;
                                foreach (var col in elem.Columns) totalWeight += col.Width > 0 ? col.Width : 1;
                                if (totalWeight <= 0) totalWeight = elem.Columns.Count;

                                float x = 0;
                                float maxHeight = 0;
                                foreach (var col in elem.Columns)
                                {
                                    int w = col.Width > 0 ? col.Width : 1;
                                    float colWidth = paperWidth * w / totalWeight;

                                    int size = col.FontSize > 0 ? col.FontSize : 10;
                                    FontStyle style = col.IsBold ? FontStyle.Bold : FontStyle.Regular;
                                    using var colFont = new Font(fontFamily, size, style);

                                    var colFormat = new StringFormat();
                                    if (col.TextAlignment == "Center") colFormat.Alignment = StringAlignment.Center;
                                    else if (col.TextAlignment == "Right") colFormat.Alignment = StringAlignment.Far;
                                    else colFormat.Alignment = StringAlignment.Near;

                                    string colText = col.Text ?? "";
                                    var colRect = new RectangleF(x, currentY, colWidth, 1000);
                                    e.Graphics.DrawString(colText, colFont, brush, colRect, colFormat);

                                    var colSize = e.Graphics.MeasureString(colText, colFont, (int)colWidth, colFormat);
                                    if (colSize.Height > maxHeight) maxHeight = colSize.Height;
                                    x += colWidth;
                                }
                                currentY += maxHeight + 5;
                            }
                            else if (elem.IsArrayTableElement && !string.IsNullOrEmpty(elem.ArrayVariableName))
                            {
                                currentY = DrawArrayTable(e.Graphics, elem, job, paperWidth, currentY, brush, fontFamily);
                            }
                            else if (elem.IsSpaceElement)
                            {
                                int lines = elem.SpaceLines < 1 ? 1 : elem.SpaceLines;
                                currentY += lines * 16; // ~one blank text line per unit (1/100 inch)
                            }
                            else if (elem.IsSeparatorElement)
                            {
                                using var pen = new Pen(Color.Black, 1);
                                pen.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;
                                e.Graphics.DrawLine(pen, 0, currentY + 5, paperWidth, currentY + 5);
                                currentY += 15;
                            }
                            else if (elem.IsQRCodeElement && !string.IsNullOrEmpty(elem.ContentPreview))
                            {
                                try
                                {
                                    using var qrBitmap = CodeImageService.CreateQrBitmap(
                                        elem.ContentPreview, elem.ForegroundColorHex,
                                        string.IsNullOrEmpty(elem.QrLogoPath) ? null : elem.QrLogoPath, 6);
                                    float qrScale = (elem.Scale > 0 ? elem.Scale : 100) / 100f;
                                    float qrTarget = paperWidth * 0.55f * qrScale;
                                    currentY += DrawScaledToWidth(e.Graphics, qrBitmap, paperWidth, currentY, qrTarget);
                                }
                                catch { }
                            }
                            else if (elem.IsBarcodeElement && !string.IsNullOrEmpty(elem.ContentPreview))
                            {
                                try
                                {
                                    using var barcodeBitmap = CodeImageService.CreateBarcodeBitmap(
                                        elem.ContentPreview, elem.BarcodeType,
                                        (int)(paperWidth * 3), 200);
                                    currentY += DrawCentered(e.Graphics, barcodeBitmap, paperWidth, currentY, paperWidth - 10);
                                }
                                catch { }
                            }
                            else if (elem.IsImageElement && !string.IsNullOrEmpty(elem.ImagePath) && System.IO.File.Exists(elem.ImagePath))
                            {
                                try
                                {
                                    using var raw = (Bitmap)Image.FromFile(elem.ImagePath);
                                    using var logo = new Bitmap(raw);
                                    float imgScale = (elem.Scale > 0 ? elem.Scale : 100) / 100f;
                                    float imgTarget = paperWidth * 0.7f * imgScale;
                                    currentY += DrawScaledToWidth(e.Graphics, logo, paperWidth, currentY, imgTarget);
                                }
                                catch { }
                            }
                        }
                    }
                };

                printDocument.Print();
                job.IsCompleted = true;
                return true;
            }
            catch (Exception ex)
            {
                job.ErrorMessage = ex.Message;
                job.IsCompleted = false;
                return false;
            }
        }
    }
}

