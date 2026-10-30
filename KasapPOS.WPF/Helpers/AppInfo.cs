using System.IO;
using KasapPOS.Services;

namespace KasapPOS.WPF.Helpers;

/// <summary>
/// Uygulama sürümü ve destek ekranında gösterilen yerel yollar.
/// </summary>
public static class AppInfo
{
    public static string Version { get; } =
        typeof(App).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    public static string VersionDisplay => $"KasapPOS v{Version}";

    public static string DatabasePath => BackupService.ResolveDatabasePath();

    public static string BackupDirectory => new BackupService().BackupDirectory;

    public static string LogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "KasapPOS",
        "error.log");

    public static string SupportDirectory
    {
        get
        {
            var databaseDirectory = Path.GetDirectoryName(DatabasePath);
            if (string.IsNullOrWhiteSpace(databaseDirectory))
            {
                databaseDirectory = Environment.CurrentDirectory;
            }

            return Path.Combine(databaseDirectory, "Destek");
        }
    }
}
