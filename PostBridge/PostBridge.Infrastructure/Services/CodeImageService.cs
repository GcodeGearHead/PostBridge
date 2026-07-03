using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using QRCoder;

namespace PostBridge.Infrastructure.Services;

/// <summary>
/// Generates QR codes and barcodes as bitmaps / PNG bytes. Shared by the live
/// preview (PNG bytes -> WinUI BitmapImage) and the printer (System.Drawing.Bitmap).
/// </summary>
public static class CodeImageService
{
    public static Bitmap CreateQrBitmap(string content, string darkColorHex = "#000000", string? logoPath = null, int pixelsPerModule = 10)
    {
        if (string.IsNullOrEmpty(content)) content = " ";

        Color dark;
        try { dark = ColorTranslator.FromHtml(string.IsNullOrWhiteSpace(darkColorHex) ? "#000000" : darkColorHex); }
        catch { dark = Color.Black; }

        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(content, QRCodeGenerator.ECCLevel.Q);
        using var qrCode = new QRCode(data);

        Bitmap? logo = null;
        try
        {
            if (!string.IsNullOrEmpty(logoPath) && File.Exists(logoPath))
            {
                using var raw = (Bitmap)Image.FromFile(logoPath);
                logo = new Bitmap(raw);
            }

            return qrCode.GetGraphic(pixelsPerModule, dark, Color.White, logo, 18, 4, true);
        }
        finally
        {
            logo?.Dispose();
        }
    }

    public static Bitmap CreateBarcodeBitmap(string content, string barcodeType = "CODE_128", int widthPx = 320, int heightPx = 90)
    {
        if (string.IsNullOrEmpty(content)) content = "0";

        var writer = new ZXing.BarcodeWriterPixelData
        {
            Format = ParseFormat(barcodeType),
            Options = new ZXing.Common.EncodingOptions
            {
                Height = heightPx,
                Width = widthPx,
                Margin = 2,
                PureBarcode = false
            }
        };

        var pixelData = writer.Write(content);
        return PixelDataToBitmap(pixelData);
    }

    /// <summary>Converts ZXing BGRA pixel data into a System.Drawing.Bitmap.</summary>
    private static Bitmap PixelDataToBitmap(ZXing.Rendering.PixelData pixelData)
    {
        var bitmap = new Bitmap(pixelData.Width, pixelData.Height, PixelFormat.Format32bppRgb);
        var bmpData = bitmap.LockBits(
            new Rectangle(0, 0, pixelData.Width, pixelData.Height),
            ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
        try
        {
            Marshal.Copy(pixelData.Pixels, 0, bmpData.Scan0, pixelData.Pixels.Length);
        }
        finally
        {
            bitmap.UnlockBits(bmpData);
        }
        return bitmap;
    }

    public static byte[] ToPng(Bitmap bitmap)
    {
        using var ms = new MemoryStream();
        bitmap.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
        return ms.ToArray();
    }

    public static byte[] GenerateQrPng(string content, string darkColorHex = "#000000", string? logoPath = null, int pixelsPerModule = 10)
    {
        using var bmp = CreateQrBitmap(content, darkColorHex, logoPath, pixelsPerModule);
        return ToPng(bmp);
    }

    public static byte[] GenerateBarcodePng(string content, string barcodeType = "CODE_128", int widthPx = 320, int heightPx = 90)
    {
        using var bmp = CreateBarcodeBitmap(content, barcodeType, widthPx, heightPx);
        return ToPng(bmp);
    }

    private static ZXing.BarcodeFormat ParseFormat(string barcodeType) => (barcodeType ?? "").ToUpperInvariant() switch
    {
        "EAN_13" or "EAN13" => ZXing.BarcodeFormat.EAN_13,
        "EAN_8" or "EAN8" => ZXing.BarcodeFormat.EAN_8,
        "UPC_A" or "UPCA" => ZXing.BarcodeFormat.UPC_A,
        "CODE_39" or "CODE39" => ZXing.BarcodeFormat.CODE_39,
        "ITF" => ZXing.BarcodeFormat.ITF,
        "CODABAR" => ZXing.BarcodeFormat.CODABAR,
        _ => ZXing.BarcodeFormat.CODE_128,
    };
}
