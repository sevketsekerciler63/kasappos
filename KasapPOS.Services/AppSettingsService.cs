using System.Globalization;
using KasapPOS.Core;

namespace KasapPOS.Services;

public class AppSettingsService : IAppSettingsService
{
    private readonly IUnitOfWork _uow;

    public AppSettingsService(IUnitOfWork uow)
    {
        _uow = uow;
    }

    public async Task<string?> GetAsync(string key)
    {
        var settings = await _uow.AppSettings.GetAllAsync();
        return settings.FirstOrDefault(s => s.Key == key)?.Value;
    }

    public async Task<decimal> GetDecimalAsync(string key, decimal defaultValue)
    {
        var value = await GetAsync(key);
        if (decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var invariant))
        {
            return invariant;
        }

        return decimal.TryParse(value, out var parsed) ? parsed : defaultValue;
    }

    public async Task<bool> GetBoolAsync(string key, bool defaultValue)
    {
        var value = await GetAsync(key);
        return bool.TryParse(value, out var parsed) ? parsed : defaultValue;
    }

    public async Task SetAsync(string key, string? value)
    {
        AccessControl.RequireAdmin("Ayar değiştirme");
        var settings = await _uow.AppSettings.GetAllAsync();
        var existing = settings.FirstOrDefault(s => s.Key == key);
        if (existing == null)
        {
            await _uow.AppSettings.AddAsync(new AppSetting
            {
                Key = key,
                Value = value,
                IsActive = true
            });
        }
        else
        {
            existing.Value = value;
            await _uow.AppSettings.UpdateAsync(existing);
        }

        await _uow.SaveChangesAsync();
    }

    public async Task<Dictionary<string, string?>> GetAllAsync()
    {
        var settings = await _uow.AppSettings.GetAllAsync();
        return settings.ToDictionary(s => s.Key, s => s.Value, StringComparer.OrdinalIgnoreCase);
    }
}
