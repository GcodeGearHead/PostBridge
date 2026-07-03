using System.ComponentModel;

namespace PostBridge.Domain.Entities;

/// <summary>
/// Maps one property of the JSON objects inside an Array variable to a column in
/// the generated receipt table.  For example, an array variable "productos" may
/// contain objects like <c>{ "nombre": "…", "qty": 2, "precio": 50.0 }</c>; each
/// <see cref="ArrayColumnDefinition"/> says which property to pick and how to lay
/// it out in the printed table.
/// </summary>
public class ArrayColumnDefinition : INotifyPropertyChanged
{
    private string _propertyName = string.Empty;
    /// <summary>The JSON property name from the array objects (e.g. "nombre", "precio").</summary>
    public string PropertyName
    {
        get => _propertyName;
        set { if (_propertyName != value) { _propertyName = value; OnPropertyChanged(nameof(PropertyName)); } }
    }

    private string _header = string.Empty;
    /// <summary>Optional column header printed above the data rows.</summary>
    public string Header
    {
        get => _header;
        set { if (_header != value) { _header = value; OnPropertyChanged(nameof(Header)); } }
    }

    private string _textAlignment = "Left";
    /// <summary>Text alignment inside this column: Left, Center, Right.</summary>
    public string TextAlignment
    {
        get => _textAlignment;
        set { if (_textAlignment != value) { _textAlignment = value; OnPropertyChanged(nameof(TextAlignment)); } }
    }

    private int _width = 1;
    /// <summary>Proportional width weight (same semantics as <see cref="TicketColumn.Width"/>).</summary>
    public int Width
    {
        get => _width;
        set { if (_width != value && value > 0) { _width = value; OnPropertyChanged(nameof(Width)); } }
    }

    private string _format = string.Empty;
    /// <summary>
    /// Optional format pattern applied to numeric values (e.g. "N2" for two
    /// decimals, "C" for currency). Ignored for string properties.
    /// </summary>
    public string Format
    {
        get => _format;
        set { if (_format != value) { _format = value; OnPropertyChanged(nameof(Format)); } }
    }

    private bool _isBold;
    /// <summary>Whether this column is rendered in bold.</summary>
    public bool IsBold
    {
        get => _isBold;
        set { if (_isBold != value) { _isBold = value; OnPropertyChanged(nameof(IsBold)); } }
    }

    private bool _isItalic;
    /// <summary>Whether this column is rendered in italic (preview and GDI printing).</summary>
    public bool IsItalic
    {
        get => _isItalic;
        set { if (_isItalic != value) { _isItalic = value; OnPropertyChanged(nameof(IsItalic)); } }
    }

    private int _fontSize;
    /// <summary>Font size for this column; 0 means inherit the table's default size.</summary>
    public int FontSize
    {
        get => _fontSize;
        set { if (_fontSize != value) { _fontSize = value; OnPropertyChanged(nameof(FontSize)); } }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}
