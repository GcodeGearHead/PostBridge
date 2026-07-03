using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using PostBridge.Domain.Entities;
using PostBridge.Domain.Enums;
using PostBridge.Domain.Interfaces;
using PostBridge.Infrastructure.Services;

namespace PostBridge.Infrastructure.EscPos;

/// <summary>
/// Encodes a ticket into a raw ESC/POS byte stream. Text, columns and separators
/// are emitted as native commands; QR codes use the native ESC/POS QR commands;
/// barcodes and images are rasterised (GS v 0) reusing <see cref="CodeImageService"/>
/// so the output matches what the GDI preview/printer produces.
/// </summary>
public sealed class EscPosEncoder : IEscPosEncoder
{
    static EscPosEncoder()
    {
        // CP858 / CP850 etc. live in System.Text.Encoding.CodePages, not in the
        // default .NET provider — register it once so accented Spanish encodes.
        System.Text.Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    // --- ESC/POS control bytes ----------------------------------------------
    private const byte ESC = 0x1B;
    private const byte GS = 0x1D;
    private const byte LF = 0x0A;

    public byte[] Encode(PrintJob job, PrinterCapabilities caps)
    {
        caps ??= DefaultCaps(job?.PaperWidthMm ?? 80);
        var enc = ResolveEncoding(caps.CodePage, out byte codePageCmd);
        int dotsPerLine = caps.DotsPerLine > 0 ? caps.DotsPerLine : DefaultCaps(caps.PaperWidthMm).DotsPerLine;
        int charsPerLine = Math.Max(16, dotsPerLine / 12); // Font A glyph ≈ 12 dots wide

        using var ms = new MemoryStream();

        // Initialise + select code page.
        Write(ms, ESC, (byte)'@');
        Write(ms, ESC, (byte)'t', codePageCmd);

        if (job?.Elements != null)
        {
            foreach (var elem in job.Elements)
                EncodeElement(ms, elem, enc, dotsPerLine, charsPerLine, job);
        }

        // Feed clear of the head, then cut.
        Write(ms, ESC, (byte)'d', 4);
        if (caps.SupportsAutoCut)
            Write(ms, GS, (byte)'V', 1); // partial cut

        return ms.ToArray();
    }

    private void EncodeElement(MemoryStream ms, TicketElement elem, System.Text.Encoding enc, int dotsPerLine, int charsPerLine, PrintJob? job)
    {
        if (elem.IsTextElement)
        {
            EncodeText(ms, elem.ContentPreview ?? string.Empty, elem.TextAlignment, elem.IsBold, elem.FontSize, enc);
        }
        else if (elem.IsColumnsElement && elem.Columns is { Count: > 0 })
        {
            EncodeColumns(ms, elem.Columns, charsPerLine, enc);
        }
        else if (elem.IsSeparatorElement)
        {
            SetAlignment(ms, "Left");
            WriteText(ms, new string('-', charsPerLine), enc);
            Write(ms, LF);
        }
        else if (elem.IsSpaceElement)
        {
            int lines = elem.SpaceLines < 1 ? 1 : elem.SpaceLines;
            for (int i = 0; i < lines; i++) Write(ms, LF);
        }
        else if (elem.IsQRCodeElement && !string.IsNullOrEmpty(elem.ContentPreview))
        {
            EncodeQr(ms, elem.ContentPreview!, elem.Scale);
        }
        else if (elem.IsBarcodeElement && !string.IsNullOrEmpty(elem.ContentPreview))
        {
            try
            {
                using var bmp = CodeImageService.CreateBarcodeBitmap(elem.ContentPreview!, elem.BarcodeType, dotsPerLine, 160);
                AppendRaster(ms, bmp, (int)(dotsPerLine * 0.95f), dotsPerLine);
            }
            catch { /* skip unencodable barcode rather than abort the whole ticket */ }
        }
        else if (elem.IsArrayTableElement && !string.IsNullOrEmpty(elem.ArrayVariableName) && job != null)
        {
            EncodeArrayTable(ms, elem, enc, dotsPerLine, charsPerLine, job);
        }
        else if (elem.IsImageElement)
        {
            string? imagePath = null;

            // Dynamic image: resolve from job variable
            if (elem.HasDynamicImage && job != null)
            {
                var dynamicValue = job.GetVariableString(elem.DynamicImageVariable);
                if (!string.IsNullOrEmpty(dynamicValue))
                {
                    if (dynamicValue.StartsWith("data:image", StringComparison.OrdinalIgnoreCase))
                    {
                        // Base64 data URI → decode to temp file
                        try
                        {
                            int commaIdx = dynamicValue.IndexOf(',');
                            if (commaIdx >= 0)
                            {
                                var base64 = dynamicValue.Substring(commaIdx + 1);
                                var imageBytes = Convert.FromBase64String(base64);
                                var tempPath = Path.Combine(Path.GetTempPath(), $"pb_dyn_{Guid.NewGuid()}.png");
                                File.WriteAllBytes(tempPath, imageBytes);
                                imagePath = tempPath;
                            }
                        }
                        catch { }
                    }
                    else
                    {
                        // Treat as file path
                        imagePath = dynamicValue;
                    }
                }
            }

            // Fall back to static ImagePath
            if (string.IsNullOrEmpty(imagePath))
                imagePath = elem.ImagePath;

            if (!string.IsNullOrEmpty(imagePath) && File.Exists(imagePath))
            {
                try
                {
                    using var raw = (Bitmap)Image.FromFile(imagePath);
                    using var bmp = new Bitmap(raw);
                    float scale = (elem.Scale > 0 ? elem.Scale : 100) / 100f;
                    AppendRaster(ms, bmp, (int)(dotsPerLine * 0.7f * scale), dotsPerLine);
                }
                catch { }
            }
        }
    }

    // --- ArrayTable ---------------------------------------------------------

    private void EncodeArrayTable(MemoryStream ms, TicketElement elem, System.Text.Encoding enc, int dotsPerLine, int charsPerLine, PrintJob job)
    {
        var rows = job.GetVariableArray(elem.ArrayVariableName);
        if (rows == null || rows.Count == 0) return;

        var colDefs = elem.ArrayColumns?.ToList();
        if (colDefs == null || colDefs.Count == 0) return;

        // Optional header row
        if (elem.ShowArrayHeader)
        {
            var headerCols = colDefs.Select(cd => (
                text: string.IsNullOrEmpty(cd.Header) ? cd.PropertyName : cd.Header,
                width: cd.Width,
                alignment: cd.TextAlignment,
                bold: true)).ToList();
            EncodeStyledColumns(ms, headerCols, charsPerLine, enc);

            // Print a separator line below the header
            SetAlignment(ms, "Left");
            WriteText(ms, new string('-', charsPerLine), enc);
            Write(ms, LF);
        }

        // Data rows
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var dataCols = colDefs.Select(cd =>
            {
                string cellText = string.Empty;
                if (row.TryGetValue(cd.PropertyName, out var val))
                {
                    cellText = FormatCellValue(val, cd.Format);
                }

                return (
                    text: cellText,
                    width: cd.Width,
                    alignment: cd.TextAlignment,
                    bold: cd.IsBold);
            }).ToList();

            EncodeStyledColumns(ms, dataCols, charsPerLine, enc);

            // Row separator (only between rows, not after the last one)
            if (i < rows.Count - 1)
            {
                switch (elem.ArraySeparatorStyle)
                {
                    case "Line":
                        SetAlignment(ms, "Left");
                        WriteText(ms, new string('-', charsPerLine), enc);
                        Write(ms, LF);
                        break;
                    case "Space":
                        Write(ms, LF);
                        break;
                    // "None" → nothing
                }
            }
        }
    }

    /// <summary>Formats a JSON cell value using the optional format pattern.</summary>
    private static string FormatCellValue(JsonElement val, string? format)
    {
        if (val.ValueKind == JsonValueKind.Number && !string.IsNullOrEmpty(format))
        {
            try
            {
                var number = val.GetDecimal();
                return number.ToString(format, CultureInfo.InvariantCulture);
            }
            catch
            {
                return val.GetRawText();
            }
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

    // --- ApplyTypedVariables ------------------------------------------------

    /// <summary>
    /// Performs {{token}} replacement on all text-bearing elements using the
    /// String and Number variables from the job. Array and Image variables are
    /// skipped (they are expanded by their own element handlers).
    /// </summary>
    public static void ApplyTypedVariables(
        IEnumerable<TicketElement> elements,
        PrintJob job,
        IEnumerable<TicketVariable> definitions)
    {
        if (elements == null || job == null) return;

        // Build a flat string dictionary from String/Number variables
        var tokens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var defList = definitions?.ToList() ?? new List<TicketVariable>();

        foreach (var def in defList)
        {
            if (def.Type == VariableType.Array || def.Type == VariableType.Image)
                continue;

            var raw = job.GetVariableString(def.Name);
            if (raw == null)
            {
                // Use default value if present
                if (!string.IsNullOrEmpty(def.DefaultValue))
                    tokens[def.Name] = def.DefaultValue;
                continue;
            }

            if (def.Type == VariableType.Number && !string.IsNullOrEmpty(def.NumberFormat))
            {
                if (decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out var num))
                {
                    tokens[def.Name] = num.ToString(def.NumberFormat, CultureInfo.InvariantCulture);
                    continue;
                }
            }

            tokens[def.Name] = raw;
        }

        if (tokens.Count == 0) return;

        // Apply replacements to all text-bearing properties
        foreach (var elem in elements)
        {
            if (!string.IsNullOrEmpty(elem.ContentPreview))
                elem.ContentPreview = ReplaceTokens(elem.ContentPreview, tokens);

            if (elem.Columns != null)
            {
                foreach (var col in elem.Columns)
                {
                    if (!string.IsNullOrEmpty(col.Text))
                        col.Text = ReplaceTokens(col.Text, tokens);
                }
            }
        }
    }

    private static string ReplaceTokens(string text, Dictionary<string, string> tokens)
    {
        foreach (var kvp in tokens)
        {
            text = text.Replace("{{" + kvp.Key + "}}", kvp.Value, StringComparison.OrdinalIgnoreCase);
        }
        return text;
    }

    // --- Text ---------------------------------------------------------------

    private void EncodeText(MemoryStream ms, string text, string alignment, bool bold, int fontSize, System.Text.Encoding enc)
    {
        SetAlignment(ms, alignment);
        if (bold) Write(ms, ESC, (byte)'E', 1);
        Write(ms, GS, (byte)'!', SizeByte(fontSize));

        WriteText(ms, text, enc);
        Write(ms, LF);

        // Reset styles so they don't leak into the next element.
        Write(ms, GS, (byte)'!', 0);
        if (bold) Write(ms, ESC, (byte)'E', 0);
        SetAlignment(ms, "Left");
    }

    /// <summary>Lays a "Columns" row onto a single monospaced line of <paramref name="charsPerLine"/> chars.</summary>
    private void EncodeColumns(MemoryStream ms, IEnumerable<TicketColumn> columns, int charsPerLine, System.Text.Encoding enc)
    {
        var cols = columns.ToList();
        int totalWeight = cols.Sum(c => c.Width > 0 ? c.Width : 1);
        if (totalWeight <= 0) totalWeight = cols.Count;

        var sb = new StringBuilder();
        int used = 0;
        for (int i = 0; i < cols.Count; i++)
        {
            int weight = cols[i].Width > 0 ? cols[i].Width : 1;
            int width = i == cols.Count - 1
                ? Math.Max(0, charsPerLine - used)            // last cell soaks up rounding
                : Math.Max(1, (int)Math.Round((double)charsPerLine * weight / totalWeight));
            used += width;
            sb.Append(FitCell(cols[i].Text ?? string.Empty, width, cols[i].TextAlignment));
        }

        SetAlignment(ms, "Left");
        WriteText(ms, sb.ToString(), enc);
        Write(ms, LF);
    }

    /// <summary>
    /// Lays out a weighted row like <see cref="EncodeColumns"/> but toggles ESC/POS
    /// emphasis (bold) per cell. Used by array tables so individual columns can be
    /// bold. Font size/italic are not applied here: mixing character sizes on a
    /// monospaced line would break column alignment on thermal printers.
    /// </summary>
    private void EncodeStyledColumns(MemoryStream ms, List<(string text, int width, string alignment, bool bold)> cols, int charsPerLine, System.Text.Encoding enc)
    {
        int totalWeight = cols.Sum(c => c.width > 0 ? c.width : 1);
        if (totalWeight <= 0) totalWeight = cols.Count;

        SetAlignment(ms, "Left");
        int used = 0;
        for (int i = 0; i < cols.Count; i++)
        {
            int weight = cols[i].width > 0 ? cols[i].width : 1;
            int width = i == cols.Count - 1
                ? Math.Max(0, charsPerLine - used)
                : Math.Max(1, (int)Math.Round((double)charsPerLine * weight / totalWeight));
            used += width;

            var cell = FitCell(cols[i].text ?? string.Empty, width, cols[i].alignment);
            if (cols[i].bold) Write(ms, ESC, (byte)'E', 1);
            WriteText(ms, cell, enc);
            if (cols[i].bold) Write(ms, ESC, (byte)'E', 0);
        }
        Write(ms, LF);
    }

    /// <summary>Truncates or pads a cell's text to exactly <paramref name="width"/> chars per its alignment.</summary>
    private static string FitCell(string text, int width, string alignment)
    {
        if (width <= 0) return string.Empty;
        text ??= string.Empty;
        if (text.Length > width) return text.Substring(0, width);

        int pad = width - text.Length;
        return alignment switch
        {
            "Right" => new string(' ', pad) + text,
            "Center" => new string(' ', pad / 2) + text + new string(' ', pad - pad / 2),
            _ => text + new string(' ', pad),
        };
    }

    // --- Native QR ----------------------------------------------------------

    private void EncodeQr(MemoryStream ms, string content, int scalePercent)
    {
        var data = System.Text.Encoding.UTF8.GetBytes(content);
        int module = Math.Clamp((int)Math.Round(6 * (scalePercent > 0 ? scalePercent : 100) / 100.0), 1, 16);

        SetAlignment(ms, "Center");

        // Select model 2.
        Write(ms, GS, (byte)'(', (byte)'k', 4, 0, 49, 65, 50, 0);
        // Module size.
        Write(ms, GS, (byte)'(', (byte)'k', 3, 0, 49, 67, (byte)module);
        // Error correction level M (48=L,49=M,50=Q,51=H).
        Write(ms, GS, (byte)'(', (byte)'k', 3, 0, 49, 69, 49);
        // Store data (pL pH cover the 3 header bytes + payload).
        int len = data.Length + 3;
        Write(ms, GS, (byte)'(', (byte)'k', (byte)(len & 0xFF), (byte)((len >> 8) & 0xFF), 49, 80, 48);
        ms.Write(data, 0, data.Length);
        // Print the symbol.
        Write(ms, GS, (byte)'(', (byte)'k', 3, 0, 49, 81, 48);

        SetAlignment(ms, "Left");
    }

    // --- Raster (GS v 0) ----------------------------------------------------

    /// <summary>Scales a bitmap to fit the head width, thresholds to 1-bpp and emits it centered as a raster image.</summary>
    private void AppendRaster(MemoryStream ms, Bitmap source, int targetWidth, int dotsPerLine)
    {
        int width = Math.Min(Math.Max(8, targetWidth), dotsPerLine);
        int height = Math.Max(1, (int)Math.Round(source.Height * (width / (double)source.Width)));

        using var scaled = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(scaled))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.Clear(Color.White);
            g.DrawImage(source, 0, 0, width, height);
        }

        int bytesPerRow = (width + 7) / 8;
        var raster = new byte[bytesPerRow * height];

        var rect = new Rectangle(0, 0, width, height);
        var bits = scaled.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[bits.Stride];
            for (int y = 0; y < height; y++)
            {
                Marshal.Copy(bits.Scan0 + y * bits.Stride, row, 0, bits.Stride);
                for (int x = 0; x < width; x++)
                {
                    int p = x * 4;
                    byte b = row[p], gg = row[p + 1], r = row[p + 2], a = row[p + 3];
                    // Transparent pixels are paper-white; otherwise threshold on luminance.
                    bool black = a >= 128 && (0.299 * r + 0.587 * gg + 0.114 * b) < 128;
                    if (black)
                        raster[y * bytesPerRow + (x >> 3)] |= (byte)(0x80 >> (x & 7));
                }
            }
        }
        finally
        {
            scaled.UnlockBits(bits);
        }

        SetAlignment(ms, "Center");
        // GS v 0 m xL xH yL yH [data]
        Write(ms, GS, (byte)'v', (byte)'0', 0,
            (byte)(bytesPerRow & 0xFF), (byte)((bytesPerRow >> 8) & 0xFF),
            (byte)(height & 0xFF), (byte)((height >> 8) & 0xFF));
        ms.Write(raster, 0, raster.Length);
        SetAlignment(ms, "Left");
    }

    // --- Helpers ------------------------------------------------------------

    private static void SetAlignment(MemoryStream ms, string alignment)
    {
        byte n = alignment switch { "Center" => 1, "Right" => 2, _ => 0 };
        Write(ms, ESC, (byte)'a', n);
    }

    /// <summary>GS ! size byte: scales width/height up to 2x based on the designer's point size.</summary>
    private static byte SizeByte(int fontSize)
    {
        int width = fontSize >= 28 ? 1 : 0;  // bit 4..6 = width multiplier - 1
        int height = fontSize >= 20 ? 1 : 0; // bit 0..2 = height multiplier - 1
        return (byte)((width << 4) | height);
    }

    private static void WriteText(MemoryStream ms, string text, System.Text.Encoding enc)
    {
        // ESC/POS lines are terminated by LF; collapse any CRLF the design carries.
        var normalised = (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');
        var bytes = enc.GetBytes(normalised);
        ms.Write(bytes, 0, bytes.Length);
    }

    private static void Write(MemoryStream ms, params byte[] bytes) => ms.Write(bytes, 0, bytes.Length);

    private static System.Text.Encoding ResolveEncoding(string codePage, out byte escTValue)
    {
        // (escT command value, .NET code page) for the page names the auto-config produces.
        (byte cmd, int cp) map = (codePage ?? string.Empty).ToUpperInvariant().Replace("CP", "").Trim() switch
        {
            "437" => (0, 437),
            "850" => (2, 850),
            "860" => (3, 860),
            "863" => (4, 863),
            "865" => (5, 865),
            "858" => (19, 858),
            "1252" or "WPC1252" or "WINDOWS-1252" => (16, 1252),
            _ => (19, 858), // CP858 is the safe default for Western/Spanish receipts
        };
        escTValue = map.cmd;
        try { return System.Text.Encoding.GetEncoding(map.cp); }
        catch
        {
            try { return System.Text.Encoding.GetEncoding(437); }
            catch { return System.Text.Encoding.ASCII; }
        }
    }

    /// <summary>Derives sensible capabilities from a paper width when none are configured.</summary>
    public static PrinterCapabilities DefaultCaps(int paperWidthMm) => new()
    {
        PaperWidthMm = paperWidthMm <= 0 ? 80 : paperWidthMm,
        DotsPerLine = paperWidthMm <= 58 ? 384 : paperWidthMm <= 76 ? 512 : 576,
        Dpi = 203,
        SupportsAutoCut = true,
        CodePage = "CP858",
    };
}
