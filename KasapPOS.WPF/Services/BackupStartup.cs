using System.Globalization;
using KasapPOS.Services;

namespace KasapPOS.WPF.Services;

/// <summary>
/// Uygulama açılırken günlük otomatik yedeği alır. Yedek alma hatası açılışı
/// engellemez; hata günlüğe yazılır ve kullanıcı yedekleme ekranından tekrar deneyebilir.
/// </summary>
public static class BackupStartup
{
    public static async Task RunIfDueAsync()
    {
        if (string.Equals(
                Environment.GetEnvironmentVariable("KASAPPOS_DISABLE_AUTO_BACKUP"),
                "1",
                StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var settings = await ServiceLocator.RunAsync(async uow =>
            await ServiceLocator.CreateSettingsService(uow).GetAllAsync());

        var enabled = !settings.TryGetValue("AutoBackupEnabled", out var enabledText) ||
                      !string.Equals(enabledText, "false", StringComparison.OrdinalIgnoreCase);
        if (!enabled)
        {
            return;
        }

        var service = new BackupService();
        if (!service.IsDailyBackupDue(DateTime.Now))
        {
            return;
        }

        settings.TryGetValue("BackupSecondaryPath", out var secondaryPath);
        var retention = 30;
        if (settings.TryGetValue("BackupRetentionCount", out var retentionText) &&
            int.TryParse(retentionText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            retention = Math.Clamp(parsed, 1, 365);
        }

        await service.CreateBackupAsync(
            BackupKind.Otomatik,
            secondaryDirectory: string.IsNullOrWhiteSpace(secondaryPath) ? null : secondaryPath);
        service.PruneAutomaticBackups(retention);
    }
}
