using PostBridge.Domain.Entities;

namespace PostBridge.Domain.Interfaces;

/// <summary>Loads and saves the persisted <see cref="AppSettings"/>.</summary>
public interface IAppSettingsStore
{
    AppSettings Load();
    void Save(AppSettings settings);
}
