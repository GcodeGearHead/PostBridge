using System.ComponentModel;
using PostBridge.Domain.Enums;

namespace PostBridge.Domain.Entities;

public class ArrayFieldDefinition : INotifyPropertyChanged
{
    private string _name = string.Empty;
    public string Name
    {
        get => _name;
        set { if (_name != value) { _name = value; OnPropertyChanged(nameof(Name)); } }
    }

    private VariableType _type = VariableType.String;
    public VariableType Type
    {
        get => _type;
        set { if (_type != value) { _type = value; OnPropertyChanged(nameof(Type)); } }
    }

    private string _description = string.Empty;
    public string Description
    {
        get => _description;
        set { if (_description != value) { _description = value; OnPropertyChanged(nameof(Description)); } }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}
