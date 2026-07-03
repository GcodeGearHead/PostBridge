using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using global::PostBridge.Domain.Entities;
using global::PostBridge.Domain.Enums;

namespace PostBridge.Infrastructure.Services;

/// <summary>Renders a ticket template to a standalone HTML preview that mirrors the in-app live preview.</summary>
public static class TicketHtmlRenderer
{
    public static string Render(TicketTemplate template)
    {
        int paperPx = template.PaperWidthMm <= 58 ? 220 : 300;
        string fontCss = CssFontFamily(template.FontFamily);
        var sb = new StringBuilder();

        sb.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\">");
        sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        sb.Append($"<title>{WebUtility.HtmlEncode(template.Name)}</title>");
        sb.Append("<style>");
        sb.Append($"body{{margin:0;background:#252525;font-family:{fontCss};display:flex;justify-content:center;padding:32px;}}");
        sb.Append($".paper{{background:#fff;color:#000;width:{paperPx}px;padding:18px 16px;box-shadow:0 8px 30px rgba(0,0,0,.45);font-family:{fontCss};}}");
        sb.Append(".el{margin:0 0 6px 0;word-wrap:break-word;white-space:pre-wrap;}");
        sb.Append(".sep{border:none;border-top:1px dashed #999;margin:8px 0;}");
        sb.Append(".img{display:block;margin:6px auto;}");
        sb.Append("</style></head><body><div class=\"paper\">");

        foreach (var el in template.Elements)
        {
            RenderElementDesign(sb, el, paperPx);
        }

        sb.Append("</div></body></html>");
        return sb.ToString();
    }

    /// <summary>
    /// Renders the template with actual data from a <see cref="PrintJob"/>.
    /// Resolves {{tokens}} from job variables, expands ArrayTable rows,
    /// and embeds dynamic images inline.
    /// </summary>
    public static string Render(TicketTemplate template, PrintJob job)
    {
        int paperPx = template.PaperWidthMm <= 58 ? 220 : 300;
        string fontCss = CssFontFamily(template.FontFamily);
        var sb = new StringBuilder();

        sb.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\">");
        sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        sb.Append($"<title>{WebUtility.HtmlEncode(template.Name)}</title>");
        sb.Append("<style>");
        sb.Append($"body{{margin:0;background:#252525;font-family:{fontCss};display:flex;justify-content:center;padding:32px;}}");
        sb.Append($".paper{{background:#fff;color:#000;width:{paperPx}px;padding:18px 16px;box-shadow:0 8px 30px rgba(0,0,0,.45);font-family:{fontCss};}}");
        sb.Append(".el{margin:0 0 6px 0;word-wrap:break-word;white-space:pre-wrap;}");
        sb.Append(".sep{border:none;border-top:1px dashed #999;margin:8px 0;}");
        sb.Append(".img{display:block;margin:6px auto;}");
        sb.Append($".arr-table{{width:100%;border-collapse:collapse;font-family:{fontCss};font-size:13px;margin:6px 0;}}");
        sb.Append(".arr-table th{border-bottom:1px dashed #999;padding:3px 4px;font-weight:700;text-align:left;}");
        sb.Append(".arr-table td{padding:3px 4px;}");
        sb.Append("</style></head><body><div class=\"paper\">");

        // Build token dictionary for {{}} replacement
        var tokens = BuildTokenDictionary(job, template.Variables);

        foreach (var el in template.Elements)
        {
            RenderElementLive(sb, el, paperPx, job, tokens);
        }

        sb.Append("</div></body></html>");
        return sb.ToString();
    }

    // --- Design-time rendering (no job data) --------------------------------

    private static void RenderElementDesign(StringBuilder sb, TicketElement el, int paperPx)
    {
        if (el.IsTextElement)
        {
            int size = el.FontSize > 0 ? el.FontSize : 16;
            string weight = el.IsBold ? "700" : "400";
            string align = el.TextAlignment switch { "Center" => "center", "Right" => "right", _ => "left" };
            string text = WebUtility.HtmlEncode(el.ContentPreview ?? "");
            sb.Append($"<div class=\"el\" style=\"font-size:{size}px;font-weight:{weight};text-align:{align};\">{text}</div>");
        }
        else if (el.IsColumnsElement && el.Columns is { Count: > 0 })
        {
            RenderColumnsHtml(sb, el.Columns);
        }
        else if (el.IsSeparatorElement)
        {
            sb.Append("<hr class=\"sep\">");
        }
        else if (el.IsSpaceElement)
        {
            sb.Append($"<div style=\"height:{(el.SpaceLines < 1 ? 1 : el.SpaceLines) * 16}px;\"></div>");
        }
        else if (el.IsQRCodeElement && !string.IsNullOrEmpty(el.ContentPreview))
        {
            try
            {
                var png = CodeImageService.GenerateQrPng(el.ContentPreview, el.ForegroundColorHex,
                    string.IsNullOrEmpty(el.QrLogoPath) ? null : el.QrLogoPath, 8);
                int w = Math.Min(paperPx - 24, 130 * (el.Scale > 0 ? el.Scale : 100) / 100);
                sb.Append($"<img class=\"img\" width=\"{w}\" src=\"data:image/png;base64,{Convert.ToBase64String(png)}\">");
            }
            catch { }
        }
        else if (el.IsBarcodeElement && !string.IsNullOrEmpty(el.ContentPreview))
        {
            try
            {
                var png = CodeImageService.GenerateBarcodePng(el.ContentPreview, el.BarcodeType, 320, 90);
                sb.Append($"<img class=\"img\" width=\"{paperPx - 24}\" src=\"data:image/png;base64,{Convert.ToBase64String(png)}\">");
            }
            catch { }
        }
        else if (el.IsArrayTableElement)
        {
            // Design-time placeholder: styled table with column headers and 2 example rows
            RenderArrayTablePlaceholder(sb, el);
        }
        else if (el.IsImageElement)
        {
            if (el.HasDynamicImage && string.IsNullOrEmpty(el.ImagePath))
            {
                // Dynamic image placeholder
                sb.Append($"<div style=\"border:2px dashed #aaa;padding:20px;text-align:center;color:#888;font-size:13px;margin:6px 0;\">");
                sb.Append($"{{{{{WebUtility.HtmlEncode(el.DynamicImageVariable)}}}}}");
                sb.Append("</div>");
            }
            else if (!string.IsNullOrEmpty(el.ImagePath) && File.Exists(el.ImagePath))
            {
                try
                {
                    var bytes = File.ReadAllBytes(el.ImagePath);
                    string mime = MimeFromPath(el.ImagePath);
                    int w = Math.Min(paperPx - 24, (int)(paperPx * 0.7 * (el.Scale > 0 ? el.Scale : 100) / 100));
                    sb.Append($"<img class=\"img\" width=\"{w}\" src=\"data:{mime};base64,{Convert.ToBase64String(bytes)}\">");
                }
                catch { }
            }
        }
    }

    // --- Live rendering (with job data) -------------------------------------

    private static void RenderElementLive(StringBuilder sb, TicketElement el, int paperPx, PrintJob job, Dictionary<string, string> tokens)
    {
        if (el.IsTextElement)
        {
            int size = el.FontSize > 0 ? el.FontSize : 16;
            string weight = el.IsBold ? "700" : "400";
            string align = el.TextAlignment switch { "Center" => "center", "Right" => "right", _ => "left" };
            string text = WebUtility.HtmlEncode(ReplaceTokens(el.ContentPreview ?? "", tokens));
            sb.Append($"<div class=\"el\" style=\"font-size:{size}px;font-weight:{weight};text-align:{align};\">{text}</div>");
        }
        else if (el.IsColumnsElement && el.Columns is { Count: > 0 })
        {
            // Replace tokens in column texts for live rendering
            var resolvedCols = el.Columns.Select(c => new TicketColumn
            {
                Text = ReplaceTokens(c.Text ?? "", tokens),
                TextAlignment = c.TextAlignment,
                IsBold = c.IsBold,
                FontSize = c.FontSize,
                Width = c.Width,
            });
            RenderColumnsHtml(sb, resolvedCols);
        }
        else if (el.IsSeparatorElement)
        {
            sb.Append("<hr class=\"sep\">");
        }
        else if (el.IsSpaceElement)
        {
            sb.Append($"<div style=\"height:{(el.SpaceLines < 1 ? 1 : el.SpaceLines) * 16}px;\"></div>");
        }
        else if (el.IsQRCodeElement && !string.IsNullOrEmpty(el.ContentPreview))
        {
            try
            {
                string content = ReplaceTokens(el.ContentPreview, tokens);
                var png = CodeImageService.GenerateQrPng(content, el.ForegroundColorHex,
                    string.IsNullOrEmpty(el.QrLogoPath) ? null : el.QrLogoPath, 8);
                int w = Math.Min(paperPx - 24, 130 * (el.Scale > 0 ? el.Scale : 100) / 100);
                sb.Append($"<img class=\"img\" width=\"{w}\" src=\"data:image/png;base64,{Convert.ToBase64String(png)}\">");
            }
            catch { }
        }
        else if (el.IsBarcodeElement && !string.IsNullOrEmpty(el.ContentPreview))
        {
            try
            {
                string content = ReplaceTokens(el.ContentPreview, tokens);
                var png = CodeImageService.GenerateBarcodePng(content, el.BarcodeType, 320, 90);
                sb.Append($"<img class=\"img\" width=\"{paperPx - 24}\" src=\"data:image/png;base64,{Convert.ToBase64String(png)}\">");
            }
            catch { }
        }
        else if (el.IsArrayTableElement && !string.IsNullOrEmpty(el.ArrayVariableName))
        {
            RenderArrayTableLive(sb, el, job);
        }
        else if (el.IsImageElement)
        {
            string? imgSrc = null;

            // Dynamic image: resolve from job variable
            if (el.HasDynamicImage)
            {
                var dynamicValue = job.GetVariableString(el.DynamicImageVariable);
                if (!string.IsNullOrEmpty(dynamicValue))
                {
                    if (dynamicValue.StartsWith("data:image", StringComparison.OrdinalIgnoreCase))
                    {
                        // Already a data URI — use directly
                        imgSrc = dynamicValue;
                    }
                    else if (File.Exists(dynamicValue))
                    {
                        try
                        {
                            var bytes = File.ReadAllBytes(dynamicValue);
                            string mime = MimeFromPath(dynamicValue);
                            imgSrc = $"data:{mime};base64,{Convert.ToBase64String(bytes)}";
                        }
                        catch { }
                    }
                }
            }

            // Fall back to static ImagePath
            if (imgSrc == null && !string.IsNullOrEmpty(el.ImagePath) && File.Exists(el.ImagePath))
            {
                try
                {
                    var bytes = File.ReadAllBytes(el.ImagePath);
                    string mime = MimeFromPath(el.ImagePath);
                    imgSrc = $"data:{mime};base64,{Convert.ToBase64String(bytes)}";
                }
                catch { }
            }

            if (imgSrc != null)
            {
                int w = Math.Min(paperPx - 24, (int)(paperPx * 0.7 * (el.Scale > 0 ? el.Scale : 100) / 100));
                sb.Append($"<img class=\"img\" width=\"{w}\" src=\"{imgSrc}\">");
            }
        }
    }

    // --- ArrayTable helpers -------------------------------------------------

    private static void RenderArrayTablePlaceholder(StringBuilder sb, TicketElement el)
    {
        var colDefs = el.ArrayColumns?.ToList();
        if (colDefs == null || colDefs.Count == 0)
        {
            sb.Append("<div style=\"border:2px dashed #aaa;padding:12px;text-align:center;color:#888;font-size:13px;margin:6px 0;\">");
            sb.Append($"Tabla: {{{{{WebUtility.HtmlEncode(el.ArrayVariableName ?? "")}}}}}");
            sb.Append("</div>");
            return;
        }

        sb.Append("<table style=\"width:100%;border-collapse:collapse;font-family:'Consolas','Courier New',monospace;font-size:13px;margin:6px 0;border:1px dashed #ccc;\">");

        // Header row
        if (el.ShowArrayHeader)
        {
            sb.Append("<tr style=\"border-bottom:1px dashed #999;\">");
            foreach (var col in colDefs)
            {
                string header = WebUtility.HtmlEncode(string.IsNullOrEmpty(col.Header) ? col.PropertyName : col.Header);
                sb.Append($"<th style=\"padding:4px 6px;{ColCss(col, header: true)}\">{header}</th>");
            }
            sb.Append("</tr>");
        }

        // 2 example rows
        for (int row = 1; row <= 2; row++)
        {
            sb.Append("<tr>");
            foreach (var col in colDefs)
            {
                string example = !string.IsNullOrEmpty(col.Format) ? $"0.00" : $"···";
                sb.Append($"<td style=\"padding:4px 6px;color:#aaa;{ColCss(col, header: false)}\">{example}</td>");
            }
            sb.Append("</tr>");
        }

        sb.Append("</table>");
    }

    private static void RenderArrayTableLive(StringBuilder sb, TicketElement el, PrintJob job)
    {
        var rows = job.GetVariableArray(el.ArrayVariableName);
        var colDefs = el.ArrayColumns?.ToList();
        if (colDefs == null || colDefs.Count == 0 || rows == null || rows.Count == 0) return;

        sb.Append("<table class=\"arr-table\">");

        // Header row
        if (el.ShowArrayHeader)
        {
            sb.Append("<tr>");
            foreach (var col in colDefs)
            {
                string header = WebUtility.HtmlEncode(string.IsNullOrEmpty(col.Header) ? col.PropertyName : col.Header);
                sb.Append($"<th style=\"{ColCss(col, header: true)}\">{header}</th>");
            }
            sb.Append("</tr>");
        }

        // Data rows
        foreach (var row in rows)
        {
            sb.Append("<tr>");
            foreach (var col in colDefs)
            {
                string cellText = string.Empty;
                if (row.TryGetValue(col.PropertyName, out var val))
                {
                    cellText = FormatCellValue(val, col.Format);
                }

                sb.Append($"<td style=\"{ColCss(col, header: false)}\">{WebUtility.HtmlEncode(cellText)}</td>");
            }
            sb.Append("</tr>");

            // Row separator
            if (el.ArraySeparatorStyle == "Line")
            {
                sb.Append($"<tr><td colspan=\"{colDefs.Count}\" style=\"border-bottom:1px dashed #ccc;padding:0;\"></td></tr>");
            }
            else if (el.ArraySeparatorStyle == "Space")
            {
                sb.Append($"<tr><td colspan=\"{colDefs.Count}\" style=\"padding:4px 0;\"></td></tr>");
            }
        }

        sb.Append("</table>");
    }

    /// <summary>Inline CSS for an array-table cell: alignment, weight, italic and size.</summary>
    private static string ColCss(ArrayColumnDefinition col, bool header)
    {
        string align = col.TextAlignment switch { "Center" => "center", "Right" => "right", _ => "left" };
        var s = new StringBuilder($"text-align:{align};");
        if (header || col.IsBold) s.Append("font-weight:700;");
        if (!header && col.IsItalic) s.Append("font-style:italic;");
        if (col.FontSize > 0) s.Append($"font-size:{col.FontSize}px;");
        return s.ToString();
    }

    /// <summary>Builds a safe CSS font-family value with a monospace fallback.</summary>
    private static string CssFontFamily(string? family)
    {
        if (string.IsNullOrWhiteSpace(family)) return "'Consolas','Courier New',monospace";
        var safe = family.Replace("'", string.Empty).Replace("\"", string.Empty).Replace(";", string.Empty);
        return $"'{safe}','Consolas','Courier New',monospace";
    }

    // --- Columns helper -----------------------------------------------------

    private static void RenderColumnsHtml(StringBuilder sb, IEnumerable<TicketColumn> columns)
    {
        sb.Append("<div class=\"el\" style=\"display:flex;width:100%;\">");
        foreach (var col in columns)
        {
            int size = col.FontSize > 0 ? col.FontSize : 16;
            string weight = col.IsBold ? "700" : "400";
            string align = col.TextAlignment switch { "Center" => "center", "Right" => "right", _ => "left" };
            int w = col.Width > 0 ? col.Width : 1;
            string text = WebUtility.HtmlEncode(col.Text ?? "");
            sb.Append($"<div style=\"flex:{w};font-size:{size}px;font-weight:{weight};text-align:{align};overflow:hidden;\">{text}</div>");
        }
        sb.Append("</div>");
    }

    // --- Shared helpers -----------------------------------------------------

    private static Dictionary<string, string> BuildTokenDictionary(PrintJob job, IEnumerable<TicketVariable>? definitions)
    {
        var tokens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (job == null) return tokens;

        var defList = definitions?.ToList() ?? new List<TicketVariable>();

        foreach (var def in defList)
        {
            if (def.Type == VariableType.Array || def.Type == VariableType.Image)
                continue;

            var raw = job.GetVariableString(def.Name);
            if (raw == null)
            {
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

        return tokens;
    }

    private static string ReplaceTokens(string text, Dictionary<string, string> tokens)
    {
        foreach (var kvp in tokens)
        {
            text = text.Replace("{{" + kvp.Key + "}}", kvp.Value, StringComparison.OrdinalIgnoreCase);
        }
        return text;
    }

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

    private static string MimeFromPath(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".bmp" => "image/bmp",
        _ => "image/png",
    };
}
