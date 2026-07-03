using System;
using System.IO;
using System.Text.Json;
using global::PostBridge.Domain.Entities;
using global::PostBridge.Domain.Interfaces;

namespace PostBridge.Infrastructure.Services;

/// <summary>
/// Persists <see cref="AppSettings"/> as a JSON file. The path is supplied by the
/// host (typically <c>ApplicationData.Current.LocalFolder</c>), keeping this
/// service free of any WinRT dependency and easy to test.
/// </summary>
public class JsonAppSettingsStore : IAppSettingsStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly string _path;

    public JsonAppSettingsStore(string filePath) => _path = filePath;

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(_path))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path)) ?? new AppSettings();
        }
        catch
        {
        }
        return new AppSettings();
    }

    public void Save(AppSettings settings)
    {
        try
        {
            File.WriteAllText(_path, JsonSerializer.Serialize(settings, Options));
        }
        catch
        {
        }
    }
}
