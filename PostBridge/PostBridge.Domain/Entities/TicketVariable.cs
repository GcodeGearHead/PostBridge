using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using PostBridge.Domain.Enums;

namespace PostBridge.Domain.Entities;

/// <summary>
/// A named placeholder a ticket template exposes. In the design it is written as
/// <c>{{Name}}</c> inside any text / QR / barcode element (inheriting that
/// element's style); at print time the bridge replaces it with the value sent in
/// the request, falling back to <see cref="DefaultValue"/> when none is provided.
///
/// Variables now carry a <see cref="Type"/> that determines how the bridge
/// deserialises and the encoder/renderer expand them:
/// <list type="bullet">
///   <item><see cref="VariableType.String"/>: plain text replacement.</item>
///   <item><see cref="VariableType.Number"/>: culture-invariant numeric, with optional format.</item>
///   <item><see cref="VariableType.Array"/>: array of objects → expanded into rows by an ArrayTable element.</item>
///   <item><see cref="VariableType.Image"/>: Base64 data-URI or URL → resolved to a temp file for raster printing.</item>
/// </list>
/// </summary>
public class TicketVariable : INotifyPropertyChanged
{
    private string _name = string.Empty;
    /// <summary>Key used in the layout as {{Name}} and in the print request.</summary>
    public string Name
    {
        get => _name;
        set { if (_name != value) { _name = value; OnPropertyChanged(nameof(Name)); OnPropertyChanged(nameof(Token)); } }
    }

    private VariableType _type = VariableType.String;
    /// <summary>Data type of the variable. Determines how the value is parsed and rendered.</summary>
    public VariableType Type
    {
        get => _type;
        set
        {
            if (_type != value)
            {
                _type = value;
                OnPropertyChanged(nameof(Type));
                OnPropertyChanged(nameof(IsStringType));
                OnPropertyChanged(nameof(IsNumberType));
                OnPropertyChanged(nameof(IsArrayType));
                OnPropertyChanged(nameof(IsImageType));
                OnPropertyChanged(nameof(TypeLabel));
            }
        }
    }

    private string _defaultValue = string.Empty;
    public string DefaultValue
    {
        get => _defaultValue;
        set { if (_defaultValue != value) { _defaultValue = value; OnPropertyChanged(nameof(DefaultValue)); } }
    }

    private string _description = string.Empty;
    public string Description
    {
        get => _description;
        set { if (_description != value) { _description = value; OnPropertyChanged(nameof(Description)); } }
    }

    private string _numberFormat = string.Empty;
    /// <summary>
    /// Format pattern for <see cref="VariableType.Number"/> values (e.g. "N2", "C2").
    /// Ignored for other types.
    /// </summary>
    public string NumberFormat
    {
        get => _numberFormat;
        set { if (_numberFormat != value) { _numberFormat = value; OnPropertyChanged(nameof(NumberFormat)); } }
    }

    /// <summary>
    /// Column definitions for <see cref="VariableType.Array"/> variables.
    /// Each entry maps a JSON property from the array objects to a table column
    /// with alignment, width, and format settings.
    /// </summary>
    public ObservableCollection<ArrayColumnDefinition> ArrayColumns { get; set; } = new();

    public ObservableCollection<ArrayFieldDefinition> Fields { get; set; } = new();

    private bool _showArrayHeader = true;
    /// <summary>Whether to print a header row above the array data rows.</summary>
    public bool ShowArrayHeader
    {
        get => _showArrayHeader;
        set { if (_showArrayHeader != value) { _showArrayHeader = value; OnPropertyChanged(nameof(ShowArrayHeader)); } }
    }

    /// <summary>The token to insert in the design, e.g. "{{total}}".</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Token => string.IsNullOrWhiteSpace(Name) ? string.Empty : "{{" + Name + "}}";

    // --- Type helpers for data binding ---

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsStringType => Type == VariableType.String;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsNumberType => Type == VariableType.Number;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsArrayType => Type == VariableType.Array;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsImageType => Type == VariableType.Image;

    [System.Text.Json.Serialization.JsonIgnore]
    public string TypeLabel => Type switch
    {
        VariableType.String => "Texto",
        VariableType.Number => "Número",
        VariableType.Array => "Array",
        VariableType.Image => "Imagen",
        _ => Type.ToString(),
    };

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}
