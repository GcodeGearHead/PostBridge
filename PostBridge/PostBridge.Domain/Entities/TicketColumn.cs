using System.ComponentModel;

namespace PostBridge.Domain.Entities;

/// <summary>
/// One cell of a "Columns" ticket element (e.g. a receipt line with a label on
/// the left and a price on the right). Its text supports {{variable}} tokens.
/// </summary>
public class TicketColumn : INotifyPropertyChanged
{
    private string _text = string.Empty;
    public string Text
    {
        get => _text;
        set { if (_text != value) { _text = value; OnPropertyChanged(nameof(Text)); } }
    }

    private string _textAlignment = "Left";
    public string TextAlignment
    {
        get => _textAlignment;
        set { if (_textAlignment != value) { _textAlignment = value; OnPropertyChanged(nameof(TextAlignment)); } }
    }

    private bool _isBold;
    public bool IsBold
    {
        get => _isBold;
        set { if (_isBold != value) { _isBold = value; OnPropertyChanged(nameof(IsBold)); } }
    }

    private int _fontSize = 16;
    public int FontSize
    {
        get => _fontSize;
        set { if (_fontSize != value) { _fontSize = value; OnPropertyChanged(nameof(FontSize)); } }
    }

    /// <summary>Proportional width weight (1 = equal share of the line).</summary>
    private int _width = 1;
    public int Width
    {
        get => _width;
        set { if (_width != value && value > 0) { _width = value; OnPropertyChanged(nameof(Width)); } }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}
