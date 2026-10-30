using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Data.Sqlite;

namespace KasapPOS.Services;

public sealed record SupportBundleInfo(string FilePath, DateTime CreatedAt, long SizeBytes);

/// <summary>
/// Destek ekibine gönderilecek sistem bilgisi, güvenli ayarlar, hata kaydı ve
/// son denetim kayıtlarını tek bir ZIP dosyasında toplar. Müşteri veritabanı
/// dosyası gizlilik nedeniyle pakete eklenmez.
/// </summary>
public sealed class SupportBundleService
{
    private static readonly string[] SettingKeys =
    {
        "CompanyName",
        "CompanyAddress",
        "CompanyPhone",
        "AutoPrintReceipt",
        "ReceiptPrinterName",
        "LabelPrinterName",
        "LabelWidthMm",
        "LabelHeightMm",
        "ScaleBarcodePrefix",
        "ScaleBarcodeFormat",
        "ScaleWeightUnit",
        "ScaleAutoDetect",
        "CashierDiscountLimitPercent",
        "AutoBackupEnabled",
        "BackupRetentionCount",
        "BackupSecondaryPath"
    };

    private static readonly string[] Tables =
    {
        "Products", "Categories", "Customers", "Sales", "SaleItems", "Payments",
        "StockMovements", "Users", "CustomerTransactions", "AppSettings",
        "CarcassBatches", "CarcassCuts", "FinanceTransactions", "Suppliers",
        "PurchaseInvoices", "PurchaseInvoiceItems", "SupplierTransactions",
        "AuditLogs", "CashRegisterSessions"
    };

    public SupportBundleService(
        string? databasePath = null,
        string? outputDirectory = null,
        string? logPath = null,
        string? appVersion = null)
    {
        DatabasePath = BackupService.ResolveDatabasePath(databasePath);
        var databaseDirectory = Path.GetDirectoryName(DatabasePath);
        if (string.IsNullOrWhiteSpace(databaseDirectory))
        {
            databaseDirectory = Environment.CurrentDirectory;
        }

        OutputDirectory = string.IsNullOrWhiteSpace(outputDirectory)
            ? Path.Combine(databaseDirectory, "Destek")
            : Path.GetFullPath(outputDirectory);

        LogPath = string.IsNullOrWhiteSpace(logPath)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "KasapPOS",
                "error.log")
            : Path.GetFullPath(logPath);

        AppVersion = string.IsNullOrWhiteSpace(appVersion) ? "bilinmiyor" : appVersion.Trim();
    }

    public string DatabasePath { get; }

    public string OutputDirectory { get; }

    public string LogPath { get; }

    public string AppVersion { get; }

    public async Task<SupportBundleInfo> CreateAsync(CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(OutputDirectory);

        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var bundlePath = Path.Combine(OutputDirectory, $"kasappos-destek-{stamp}.zip");
        var suffix = 1;
        while (File.Exists(bundlePath))
        {
            bundlePath = Path.Combine(OutputDirectory, $"kasappos-destek-{stamp}-{suffix}.zip");
            suffix++;
        }

        var temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "KasapPOS-destek-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            var report = await BuildReportAsync(cancellationToken);
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "sistem-bilgisi.txt"),
                report,
                new UTF8Encoding(false),
                cancellationToken);

            var audit = await BuildAuditAsync(cancellationToken);
            if (!string.IsNullOrWhiteSpace(audit))
            {
                await File.WriteAllTextAsync(
                    Path.Combine(temporaryDirectory, "son-denetim-kayitlari.txt"),
                    audit,
                    new UTF8Encoding(false),
                    cancellationToken);
            }

            if (File.Exists(LogPath))
            {
                File.Copy(LogPath, Path.Combine(temporaryDirectory, "hata-kaydi.log"), true);
            }

            ZipFile.CreateFromDirectory(
                temporaryDirectory,
                bundlePath,
                CompressionLevel.Optimal,
                includeBaseDirectory: false);

            var file = new FileInfo(bundlePath);
            return new SupportBundleInfo(bundlePath, DateTime.Now, file.Length);
        }
        finally
        {
            try
            {
                Directory.Delete(temporaryDirectory, true);
            }
            catch
            {
                // Geçici klasör silinemezse destek paketi yine de oluşturulmuştur.
            }
        }
    }

    private async Task<string> BuildReportAsync(CancellationToken cancellationToken)
    {
        var report = new StringBuilder();
        report.AppendLine("KasapPOS Destek Paketi");
        report.AppendLine("======================");
        report.AppendLine($"Oluşturulma: {DateTime.Now:dd.MM.yyyy HH:mm:ss}");
        report.AppendLine($"Uygulama sürümü: {AppVersion}");
        report.AppendLine($"İşletim sistemi: {RuntimeInformation.OSDescription}");
        report.AppendLine($".NET: {RuntimeInformation.FrameworkDescription}");
        report.AppendLine($"Mimari: {RuntimeInformation.ProcessArchitecture}");
        report.AppendLine($"Kültür: {CultureInfo.CurrentCulture.Name}");
        report.AppendLine($"Makine: {Environment.MachineName}");
        report.AppendLine($"Kullanıcı: {Environment.UserName}");
        report.AppendLine($"Veritabanı: {DatabasePath}");
        report.AppendLine($"Veritabanı boyutu: {(File.Exists(DatabasePath) ? new FileInfo(DatabasePath).Length : 0):N0} bayt");
        report.AppendLine($"Hata kaydı: {LogPath}");
        report.AppendLine("Not: Müşteri veritabanı dosyası gizlilik nedeniyle bu pakete eklenmez.");
        report.AppendLine();

        if (!File.Exists(DatabasePath))
        {
            report.AppendLine("Veritabanı dosyası bulunamadı.");
            return report.ToString();
        }

        try
        {
            await using var connection = new SqliteConnection($"Data Source={DatabasePath};Mode=ReadOnly");
            await connection.OpenAsync(cancellationToken);

            report.AppendLine("Veritabanı kontrolü");
            report.AppendLine("-------------------");
            report.AppendLine($"Bütünlük: {await ScalarAsync(connection, "PRAGMA integrity_check;", cancellationToken)}");
            report.AppendLine("Tablolar:");
            foreach (var table in Tables)
            {
                if (!await TableExistsAsync(connection, table, cancellationToken))
                {
                    report.AppendLine($"  {table}: YOK");
                    continue;
                }

                var count = await ScalarAsync(connection, $"SELECT COUNT(*) FROM \"{table}\";", cancellationToken);
                report.AppendLine($"  {table}: {count}");
            }

            report.AppendLine();
            report.AppendLine("Güvenli ayarlar");
            report.AppendLine("---------------");
            var settings = await ReadSettingsAsync(connection, cancellationToken);
            foreach (var pair in settings)
            {
                report.AppendLine($"{pair.Key}: {pair.Value}");
            }

            report.AppendLine();
            report.AppendLine("Yazıcı ayarları");
            report.AppendLine("---------------");
            settings.TryGetValue("ReceiptPrinterName", out var receiptPrinter);
            settings.TryGetValue("LabelPrinterName", out var labelPrinter);
            report.AppendLine($"Fiş yazıcısı: {(string.IsNullOrWhiteSpace(receiptPrinter) ? "(Windows varsayılanı)" : receiptPrinter)}");
            report.AppendLine($"Etiket yazıcısı: {(string.IsNullOrWhiteSpace(labelPrinter) ? "(seçilmedi)" : labelPrinter)}");
        }
        catch (Exception ex)
        {
            report.AppendLine($"Veritabanı okunamadı: {ex.Message}");
        }

        return report.ToString();
    }

    private async Task<string> BuildAuditAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(DatabasePath))
        {
            return string.Empty;
        }

        try
        {
            await using var connection = new SqliteConnection($"Data Source={DatabasePath};Mode=ReadOnly");
            await connection.OpenAsync(cancellationToken);
            if (!await TableExistsAsync(connection, "AuditLogs", cancellationToken))
            {
                return string.Empty;
            }

            var builder = new StringBuilder();
            builder.AppendLine("Son 50 denetim kaydı");
            builder.AppendLine("--------------------");
            builder.AppendLine("Tarih\tKullanıcı\tRol\tİşlem\tVarlık\tAçıklama");

            await using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT CreatedAt, Username, UserRole, ActionName, EntityType, Description " +
                "FROM AuditLogs ORDER BY Id DESC LIMIT 50;";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var createdAt = reader.IsDBNull(0) ? "-" : reader.GetString(0);
                var username = reader.IsDBNull(1) ? "-" : reader.GetString(1);
                var role = reader.IsDBNull(2) ? "-" : reader.GetString(2);
                var action = reader.IsDBNull(3) ? "-" : reader.GetString(3);
                var entity = reader.IsDBNull(4) ? "-" : reader.GetString(4);
                var description = reader.IsDBNull(5) ? "-" : reader.GetString(5);
                builder.AppendLine($"{createdAt}\t{username}\t{role}\t{action}\t{entity}\t{description}");
            }

            return builder.ToString();
        }
        catch
        {
            return string.Empty;
        }
    }

    private static async Task<Dictionary<string, string>> ReadSettingsAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!await TableExistsAsync(connection, "AppSettings", cancellationToken))
        {
            return result;
        }

        var placeholders = string.Join(", ", SettingKeys.Select((_, index) => $"$key{index}"));
        await using var command = connection.CreateCommand();
        command.CommandText =
            $"SELECT Key, Value FROM AppSettings WHERE IsDeleted = 0 AND Key IN ({placeholders}) ORDER BY Key;";
        for (var index = 0; index < SettingKeys.Length; index++)
        {
            command.Parameters.AddWithValue($"$key{index}", SettingKeys[index]);
        }

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var key = reader.GetString(0);
            var value = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
            result[key] = value.Replace('\r', ' ').Replace('\n', ' ');
        }

        return result;
    }

    private static async Task<bool> TableExistsAsync(
        SqliteConnection connection,
        string table,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $name;";
        command.Parameters.AddWithValue("$name", table);
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return Convert.ToInt64(result, CultureInfo.InvariantCulture) > 0;
    }

    private static async Task<string> ScalarAsync(
        SqliteConnection connection,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result == null ? "-" : Convert.ToString(result, CultureInfo.InvariantCulture) ?? "-";
    }
}
