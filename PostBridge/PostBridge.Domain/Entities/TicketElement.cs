using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json.Serialization;

namespace PostBridge.Domain.Entities;

public class TicketElement : INotifyPropertyChanged
{
    private string _elementType = string.Empty;
    public string ElementType
    {
        get => _elementType;
        set
        {
            if (_elementType != value)
            {
                _elementType = value;
                OnPropertyChanged(nameof(ElementType));
                OnPropertyChanged(nameof(IsTextElement));
                OnPropertyChanged(nameof(IsBarcodeElement));
                OnPropertyChanged(nameof(IsQRCodeElement));
                OnPropertyChanged(nameof(IsSeparatorElement));
                OnPropertyChanged(nameof(IsImageElement));
                OnPropertyChanged(nameof(IsColumnsElement));
                OnPropertyChanged(nameof(IsArrayTableElement));
                OnPropertyChanged(nameof(IsSpaceElement));
                OnPropertyChanged(nameof(HasTextContent));
                OnPropertyChanged(nameof(DisplayName));
                OnPropertyChanged(nameof(TypeLabel));
            }
        }
    }

    /// <summary>Short human label for the element list (icon glyph chosen by the UI).</summary>
    [JsonIgnore]
    public string TypeLabel => ElementType switch
    {
        "Text" => "Texto",
        "QRCode" => "QR",
        "Barcode" => "Código de barras",
        "Image" => "Imagen / logo",
        "Separator" => "Separador",
        "Columns" => "Columnas",
        "ArrayTable" => "Tabla dinámica",
        "Space" => "Espacio",
        _ => ElementType,
    };

    /// <summary>A one-line preview of the element's content for the compact list.</summary>
    [JsonIgnore]
    public string DisplayName
    {
        get
        {
            if (ElementType == "Columns")
                return string.Join("  |  ", System.Linq.Enumerable.Select(Columns, c => c.Text));
            if (ElementType == "Separator")
                return "————————";
            if (ElementType == "Space")
                return SpaceLines <= 1 ? "Espacio (1 línea)" : $"Espacio ({SpaceLines} líneas)";
            if (ElementType == "Image")
                return string.IsNullOrEmpty(ImagePath)
                    ? (!string.IsNullOrEmpty(DynamicImageVariable) ? $"{{{{{{DynamicImageVariable}}}}}}" : "(sin imagen)")
                    : System.IO.Path.GetFileName(ImagePath);
            if (ElementType == "ArrayTable")
                return string.IsNullOrEmpty(ArrayVariableName) ? "(sin variable)" : $"{{{{{ArrayVariableName}}}}}";
            var c2 = ContentPreview ?? string.Empty;
            return string.IsNullOrWhiteSpace(c2) ? TypeLabel : (c2.Length > 40 ? c2[..40] + "…" : c2);
        }
    }

    [JsonIgnore] public bool IsTextElement => ElementType == "Text";
    [JsonIgnore] public bool IsBarcodeElement => ElementType == "Barcode";
    [JsonIgnore] public bool IsQRCodeElement => ElementType == "QRCode";
    [JsonIgnore] public bool IsSeparatorElement => ElementType == "Separator";
    [JsonIgnore] public bool IsImageElement => ElementType == "Image";
    [JsonIgnore] public bool IsColumnsElement => ElementType == "Columns";

    /// <summary>True when this element is a dynamic table bound to an Array variable.</summary>
    [JsonIgnore] public bool IsArrayTableElement => ElementType == "ArrayTable";

    /// <summary>True when this element is a blank vertical spacer.</summary>
    [JsonIgnore] public bool IsSpaceElement => ElementType == "Space";

    private int _spaceLines = 1;
    /// <summary>Number of blank lines the spacer element inserts (1..20).</summary>
    public int SpaceLines
    {
        get => _spaceLines;
        set { var v = value < 1 ? 1 : value; if (_spaceLines != v) { _spaceLines = v; OnPropertyChanged(nameof(SpaceLines)); OnPropertyChanged(nameof(DisplayName)); } }
    }

    /// <summary>Cells when <see cref="ElementType"/> is "Columns".</summary>
    public ObservableCollection<TicketColumn> Columns { get; set; } = new();

    // True for the element types that carry an editable text/URL payload.
    [JsonIgnore] public bool HasTextContent => IsTextElement || IsBarcodeElement || IsQRCodeElement;

    private string _contentPreview = string.Empty;
    public string ContentPreview
    {
        get => _contentPreview;
        set { if (_contentPreview != value) { _contentPreview = value; OnPropertyChanged(nameof(ContentPreview)); OnPropertyChanged(nameof(DisplayName)); } }
    }

    private bool _isBold;
    public bool IsBold
    {
        get => _isBold;
        set { if (_isBold != value) { _isBold = value; OnPropertyChanged(nameof(IsBold)); } }
    }

    private string _textAlignment = "Left";
    public string TextAlignment
    {
        get => _textAlignment;
        set { if (_textAlignment != value) { _textAlignment = value; OnPropertyChanged(nameof(TextAlignment)); } }
    }

    private int _fontSize = 16;
    public int FontSize
    {
        get => _fontSize;
        set { if (_fontSize != value) { _fontSize = value; OnPropertyChanged(nameof(FontSize)); } }
    }

    // Barcode symbology, e.g. CODE_128, EAN_13, CODE_39, UPC_A, ITF.
    private string _barcodeType = "CODE_128";
    public string BarcodeType
    {
        get => _barcodeType;
        set { if (_barcodeType != value) { _barcodeType = value; OnPropertyChanged(nameof(BarcodeType)); } }
    }

    // Size as a percentage (100 = default) applied to QR codes and logo/images.
    private int _scale = 100;
    public int Scale
    {
        get => _scale;
        set { if (_scale != value) { _scale = value; OnPropertyChanged(nameof(Scale)); } }
    }

    // QR foreground (dark) color as a hex string, e.g. "#000000".
    private string _foregroundColorHex = "#000000";
    public string ForegroundColorHex
    {
        get => _foregroundColorHex;
        set { if (_foregroundColorHex != value) { _foregroundColorHex = value; OnPropertyChanged(nameof(ForegroundColorHex)); } }
    }

    // Optional logo embedded in the center of a QR code (absolute file path).
    private string _qrLogoPath = string.Empty;
    public string QrLogoPath
    {
        get => _qrLogoPath;
        set { if (_qrLogoPath != value) { _qrLogoPath = value; OnPropertyChanged(nameof(QrLogoPath)); OnPropertyChanged(nameof(HasQrLogo)); } }
    }

    [JsonIgnore] public bool HasQrLogo => !string.IsNullOrEmpty(QrLogoPath);

    // Logo / image element source (absolute file path).
    private string _imagePath = string.Empty;
    public string ImagePath
    {
        get => _imagePath;
        set { if (_imagePath != value) { _imagePath = value; OnPropertyChanged(nameof(ImagePath)); OnPropertyChanged(nameof(HasImage)); OnPropertyChanged(nameof(DisplayName)); } }
    }

    [JsonIgnore] public bool HasImage => !string.IsNullOrEmpty(ImagePath);

    // --- ArrayTable properties ------------------------------------------------

    private string _arrayVariableName = string.Empty;
    /// <summary>
    /// Name of the Array variable this element is bound to. At print time the
    /// encoder reads the array from <see cref="PrintJob.Variables"/> using this
    /// key, and expands each object into a row of columns as defined by the
    /// variable's <see cref="TicketVariable.ArrayColumns"/>.
    /// </summary>
    public string ArrayVariableName
    {
        get => _arrayVariableName;
        set { if (_arrayVariableName != value) { _arrayVariableName = value; OnPropertyChanged(nameof(ArrayVariableName)); OnPropertyChanged(nameof(DisplayName)); } }
    }

    private bool _showArrayHeader = true;
    /// <summary>Whether to print a header row above the array data rows.</summary>
    public bool ShowArrayHeader
    {
        get => _showArrayHeader;
        set { if (_showArrayHeader != value) { _showArrayHeader = value; OnPropertyChanged(nameof(ShowArrayHeader)); } }
    }

    private string _arraySeparatorStyle = "None";
    /// <summary>
    /// Separator style between array rows: "None", "Line" (dashed), "Space".
    /// </summary>
    public string ArraySeparatorStyle
    {
        get => _arraySeparatorStyle;
        set { if (_arraySeparatorStyle != value) { _arraySeparatorStyle = value; OnPropertyChanged(nameof(ArraySeparatorStyle)); } }
    }

    /// <summary>
    /// Inline column definitions for this ArrayTable element. These override the
    /// variable-level ArrayColumns when present, allowing per-element customisation.
    /// </summary>
    public ObservableCollection<ArrayColumnDefinition> ArrayColumns { get; set; } = new();

    // --- Dynamic image variable -----------------------------------------------

    private string _dynamicImageVariable = string.Empty;
    /// <summary>
    /// When set, this Image element's content is resolved at print time from the
    /// named variable (which should be of type <see cref="Enums.VariableType.Image"/>).
    /// The variable value can be a Base64 data-URI or a URL.
    /// </summary>
    public string DynamicImageVariable
    {
        get => _dynamicImageVariable;
        set { if (_dynamicImageVariable != value) { _dynamicImageVariable = value; OnPropertyChanged(nameof(DynamicImageVariable)); OnPropertyChanged(nameof(HasDynamicImage)); OnPropertyChanged(nameof(DisplayName)); } }
    }

    [JsonIgnore] public bool HasDynamicImage => !string.IsNullOrEmpty(DynamicImageVariable);

    // True for the element currently selected in the designer (reveals its editor).
    private bool _isEditing;
    [JsonIgnore]
    public bool IsEditing
    {
        get => _isEditing;
        set { if (_isEditing != value) { _isEditing = value; OnPropertyChanged(nameof(IsEditing)); } }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged(string propertyName) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
