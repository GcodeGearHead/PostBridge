using System;
using System.Globalization;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace PostBridge
{
    public sealed class BoolToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            bool flag = value is bool b && b;
            if (parameter is string s && string.Equals(s, "Invert", StringComparison.OrdinalIgnoreCase))
                flag = !flag;
            return flag ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
        {
            bool visible = value is Visibility v && v == Visibility.Visible;
            if (parameter is string s && string.Equals(s, "Invert", StringComparison.OrdinalIgnoreCase))
                visible = !visible;
            return visible;
        }
    }

    /// <summary>Parses a "#RRGGBB" / "#AARRGGBB" hex string into a Color.</summary>
    public static class HexColor
    {
        public static Color Parse(string? hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return Colors.Black;
            hex = hex.TrimStart('#');
            try
            {
                byte a = 255, r, g, b;
                if (hex.Length == 8)
                {
                    a = byte.Parse(hex.Substring(0, 2), NumberStyles.HexNumber);
                    r = byte.Parse(hex.Substring(2, 2), NumberStyles.HexNumber);
                    g = byte.Parse(hex.Substring(4, 2), NumberStyles.HexNumber);
                    b = byte.Parse(hex.Substring(6, 2), NumberStyles.HexNumber);
                }
                else if (hex.Length == 6)
                {
                    r = byte.Parse(hex.Substring(0, 2), NumberStyles.HexNumber);
                    g = byte.Parse(hex.Substring(2, 2), NumberStyles.HexNumber);
                    b = byte.Parse(hex.Substring(4, 2), NumberStyles.HexNumber);
                }
                else
                {
                    return Colors.Black;
                }
                return Color.FromArgb(a, r, g, b);
            }
            catch
            {
                return Colors.Black;
            }
        }

        public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    }

    public sealed class HexToBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
            => new SolidColorBrush(HexColor.Parse(value as string));

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => value is SolidColorBrush b ? HexColor.ToHex(b.Color) : "#000000";
    }

    /// <summary>
    /// Bridges an integer model property to a string ComboBox Tag (and back), so
    /// SelectedValue/SelectedValuePath="Tag" actually matches and round-trips.
    /// </summary>
    public sealed class IntToStringConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
            => value?.ToString() ?? "";

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => int.TryParse(value as string, out int i) ? i : 0;
    }

    /// <summary>Maps an HTTP status code to a badge colour (2xx green, 3xx blue, 4xx amber, 5xx red).</summary>
    public sealed class StatusCodeToBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            int code = value is int i ? i : 0;
            Color c = code switch
            {
                >= 200 and < 300 => Color.FromArgb(255, 34, 160, 90),
                >= 300 and < 400 => Color.FromArgb(255, 42, 130, 210),
                >= 400 and < 500 => Color.FromArgb(255, 214, 154, 32),
                >= 500 => Color.FromArgb(255, 200, 62, 62),
                _ => Color.FromArgb(255, 130, 130, 130),
            };
            return new SolidColorBrush(c);
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => throw new NotSupportedException();
    }

    public sealed class HexToColorConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
            => HexColor.Parse(value as string);

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => value is Color c ? HexColor.ToHex(c) : "#000000";
    }
}
