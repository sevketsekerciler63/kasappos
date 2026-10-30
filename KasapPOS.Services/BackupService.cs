using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using KasapPOS.Data;

namespace KasapPOS.Services;

public enum BackupKind
{
    Otomatik,
    Manuel,
    GeriYuklemeOncesi
}

public sealed class BackupInfo
{
    public string FilePath { get; init; } = string.Empty;
    public string FileName => Path.GetFileName(FilePath);
    public DateTime CreatedAt { get; init; }
    public long SizeBytes { get; init; }
    public BackupKind Kind { get; init; }
    public string? SecondaryPath { get; init; }
    public string? Warning { get; init; }
}

public sealed record BackupVerification(
    bool IsValid,
    string Message,
    long ProductCount = 0,
    long SaleCount = 0,
    long UserCount = 0);

/// <summary>
/// SQLite veritabanının tutarlı kopyalarını üretir, doğrular ve geri yükler.
/// Yedek, WAL dosyalarındaki işlemleri de kapsaması için VACUUM INTO ile alınır.
/// </summary>
public class BackupService
{
    private static readonly Regex NameRegex = new(
        @"^kasappos-(?<kind>oto|manuel|guvenlik)-(?<stamp>\d{8}-\d{6})(?:-(?<suffix>\d+))?\.db$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public BackupService(string? databasePath = null, string? backupDirectory = null)
    {
        DatabasePath = ResolveDatabasePath(databasePath);

        var directory = Path.GetDirectoryName(DatabasePath);
        if (string.IsNullOrWhiteSpace(directory))
        {
            directory = Environment.CurrentDirectory;
        }

        BackupDirectory = string.IsNullOrWhiteSpace(backupDirectory)
            ? Path.Combine(directory, "Yedekler")
            : Path.GetFullPath(backupDirectory);
    }

    public string DatabasePath { get; }

    public string BackupDirectory { get; }

    public static string ResolveDatabasePath(string? databasePath = null)
    {
        var path = !string.IsNullOrWhiteSpace(databasePath)
            ? databasePath
            : Environment.GetEnvironmentVariable("KASAPPOS_DB_PATH");

        if (string.IsNullOrWhiteSpace(path))
        {
            path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "KasapPOS",
                "kasappos.db");
        }

        return Path.GetFullPath(path);
    }

    public long GetDatabaseSizeBytes()
    {
        return File.Exists(DatabasePath) ? new FileInfo(DatabasePath).Length : 0;
    }

    public async Task<BackupInfo> CreateBackupAsync(
        BackupKind kind,
        string? destinationDirectory = null,
        string? secondaryDirectory = null,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(DatabasePath))
        {
            throw new FileNotFoundException("Yedeklenecek veritabanı bulunamadı.", DatabasePath);
        }

        if (new FileInfo(DatabasePath).Length == 0)
        {
            throw new InvalidOperationException("Veritabanı dosyası boş; yedek oluşturulamadı.");
        }

        var targetDirectory = string.IsNullOrWhiteSpace(destinationDirectory)
            ? BackupDirectory
            : Path.GetFullPath(destinationDirectory);
        Directory.CreateDirectory(targetDirectory);

        var targetPath = BuildUniquePath(targetDirectory, kind, DateTime.Now);
        await CreateSnapshotAsync(DatabasePath, targetPath, cancellationToken);

        var verification = await VerifyAsync(targetPath, cancellationToken);
        if (!verification.IsValid)
        {
            TryDelete(targetPath);
            throw new InvalidOperationException($"Yedek doğrulanamadı: {verification.Message}");
        }

        string? secondaryPath = null;
        string? warning = null;
        if (!string.IsNullOrWhiteSpace(secondaryDirectory))
        {
            try
            {
                var secondaryTarget = Path.GetFullPath(
                    Path.Combine(secondaryDirectory, Path.GetFileName(targetPath)));
                Directory.CreateDirectory(secondaryDirectory);
                File.Copy(targetPath, secondaryTarget, overwrite: true);
                secondaryPath = secondaryTarget;
            }
            catch (Exception ex)
            {
                warning = $"İkincil konuma kopyalanamadı: {ex.Message}";
            }
        }

        return new BackupInfo
        {
            FilePath = targetPath,
            CreatedAt = ParseCreatedAt(targetPath) ?? DateTime.Now,
            SizeBytes = new FileInfo(targetPath).Length,
            Kind = kind,
            SecondaryPath = secondaryPath,
            Warning = warning
        };
    }

    /// <summary>
    /// Yedeği mevcut veritabanının üzerine yazar. Varsayılan olarak önce
    /// mevcut verinin güvenlik kopyasını alır; böylece yanlış yedek seçimi geri alınabilir.
    /// </summary>
    public async Task<BackupInfo?> RestoreAsync(
        string backupPath,
        bool createSafetyBackup = true,
        CancellationToken cancellationToken = default)
    {
        var sourcePath = Path.GetFullPath(backupPath);
        if (string.Equals(sourcePath, Path.GetFullPath(DatabasePath), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Seçilen dosya zaten kullanılan veritabanıdır.");
        }

        var verification = await VerifyAsync(sourcePath, cancellationToken);
        if (!verification.IsValid)
        {
            throw new InvalidOperationException($"Seçilen dosya geçerli bir KasapPOS yedeği değil: {verification.Message}");
        }

        // Upgrade and exercise a separate candidate before touching the live file.
        var stagingPath = DatabasePath + ".restore-" + Guid.NewGuid().ToString("N");
        BackupInfo? safetyBackup = null;
        var replaced = false;
        try
        {
            File.Copy(sourcePath, stagingPath, overwrite: false);
            await ValidateStartupAsync(stagingPath, cancellationToken);

            if (createSafetyBackup && File.Exists(DatabasePath) && new FileInfo(DatabasePath).Length > 0)
            {
                safetyBackup = await CreateBackupAsync(
                    BackupKind.GeriYuklemeOncesi,
                    cancellationToken: cancellationToken);
            }

            // Açık bağlantılar dosyayı kilitleyebilir; havuzu boşaltıp yan dosyaları temizle.
            SqliteConnection.ClearAllPools();
            RemoveSidecarFiles(DatabasePath);

            File.Move(stagingPath, DatabasePath, overwrite: true);
            replaced = true;

            // Geri yükleme sonrası açılışın çalıştığını doğrula.
            var restored = await VerifyAsync(DatabasePath, cancellationToken);
            if (!restored.IsValid)
            {
                throw new InvalidOperationException(
                    $"Geri yükleme sonrası veritabanı açılamadı: {restored.Message}");
            }

            return safetyBackup;
        }
        catch (Exception restoreError)
        {
            if (replaced && safetyBackup != null)
            {
                try
                {
                    SqliteConnection.ClearAllPools();
                    RemoveSidecarFiles(DatabasePath);
                    File.Copy(safetyBackup.FilePath, DatabasePath, overwrite: true);
                }
                catch (Exception rollbackError)
                {
                    throw new InvalidOperationException(
                        $"Geri yükleme ve otomatik geri dönüş başarısız. Güvenlik kopyası: {safetyBackup.FilePath}",
                        new AggregateException(restoreError, rollbackError));
                }
            }
            throw;
        }
        finally
        {
            TryDelete(stagingPath);
            RemoveSidecarFiles(stagingPath);
        }
    }

    public async Task<BackupVerification> VerifyAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return new BackupVerification(false, "Dosya bulunamadı.");
        }

        if (new FileInfo(path).Length == 0)
        {
            return new BackupVerification(false, "Dosya boş.");
        }

        try
        {
            await using var connection = new SqliteConnection(
                $"Data Source={path};Mode=ReadOnly;Pooling=False");
            await connection.OpenAsync(cancellationToken);

            await using (var integrityCommand = connection.CreateCommand())
            {
                integrityCommand.CommandText = "PRAGMA integrity_check;";
                var integrity = Convert.ToString(
                    await integrityCommand.ExecuteScalarAsync(cancellationToken),
                    CultureInfo.InvariantCulture);
                if (!string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase))
                {
                    return new BackupVerification(false, $"Bütünlük kontrolü başarısız: {integrity}");
                }
            }

            var requiredTables = new[] { "Products", "Sales", "SaleItems", "Users", "AppSettings" };
            foreach (var table in requiredTables)
            {
                await using var tableCommand = connection.CreateCommand();
                tableCommand.CommandText =
                    "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $name;";
                tableCommand.Parameters.AddWithValue("$name", table);
                var count = Convert.ToInt64(
                    await tableCommand.ExecuteScalarAsync(cancellationToken),
                    CultureInfo.InvariantCulture);
                if (count == 0)
                {
                    return new BackupVerification(false, $"Gerekli tablo eksik: {table}");
                }
            }

            var requiredColumns = new Dictionary<string, string[]>
            {
                ["Products"] = ["Id", "Name", "CategoryId", "Barcode", "Unit", "SalesPrice", "StockQuantity", "IsDeleted"],
                ["Sales"] = ["Id", "SaleNumber", "SaleDate", "TotalAmount", "PaidAmount", "PaymentMethod", "IsDeleted"],
                ["SaleItems"] = ["Id", "SaleId", "ProductId", "Quantity", "UnitPrice", "TotalPrice", "IsDeleted"],
                ["Users"] = ["Id", "Username", "PasswordHash", "Role", "IsActive", "IsDeleted"],
                ["AppSettings"] = ["Id", "Key", "Value", "IsDeleted"]
            };
            foreach (var table in requiredColumns)
                await RequireColumnsAsync(connection, table.Key, table.Value, cancellationToken);
            await using (var check = connection.CreateCommand())
            {
                check.CommandText = "PRAGMA foreign_key_check;";
                await using var reader = await check.ExecuteReaderAsync(cancellationToken);
                if (await reader.ReadAsync(cancellationToken))
                    return new BackupVerification(false, "Yedekte bozuk kayıt ilişkileri var.");
            }

            var productCount = await ScalarAsync(connection, "SELECT COUNT(*) FROM Products;", cancellationToken);
            var saleCount = await ScalarAsync(connection, "SELECT COUNT(*) FROM Sales;", cancellationToken);
            var userCount = await ScalarAsync(connection, "SELECT COUNT(*) FROM Users;", cancellationToken);

            return new BackupVerification(
                true,
                $"Yedek önkontrolü uygun: {productCount} ürün, {saleCount} satış, {userCount} kullanıcı. Geri yüklemeden önce ayrı kopyada açılış denenecek.",
                productCount,
                saleCount,
                userCount);
        }
        catch (Exception ex)
        {
            return new BackupVerification(false, $"Dosya okunamadı: {ex.Message}");
        }
    }

    public IReadOnlyList<BackupInfo> GetBackups()
    {
        if (!Directory.Exists(BackupDirectory))
        {
            return Array.Empty<BackupInfo>();
        }

        return Directory
            .EnumerateFiles(BackupDirectory, "kasappos-*.db", SearchOption.TopDirectoryOnly)
            .Select(file =>
            {
                var info = new FileInfo(file);
                var kind = ParseKind(info.Name);
                return new BackupInfo
                {
                    FilePath = info.FullName,
                    CreatedAt = ParseCreatedAt(info.Name) ?? info.LastWriteTime,
                    SizeBytes = info.Length,
                    Kind = kind
                };
            })
            .OrderByDescending(b => b.CreatedAt)
            .ThenByDescending(b => b.FileName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public BackupInfo? GetLatestBackup()
    {
        return GetBackups()
            .FirstOrDefault(b => b.Kind != BackupKind.GeriYuklemeOncesi);
    }

    public bool IsDailyBackupDue(DateTime now)
    {
        return GetBackups().All(b =>
            b.Kind == BackupKind.GeriYuklemeOncesi || b.CreatedAt.Date != now.Date);
    }

    /// <summary>En yeni otomatik yedekleri tutar, eskileri siler. Manuel/güvenlik yedeklerine dokunmaz.</summary>
    public int PruneAutomaticBackups(int keepCount = 30)
    {
        if (keepCount < 1 || !Directory.Exists(BackupDirectory))
        {
            return 0;
        }

        var obsolete = GetBackups()
            .Where(b => b.Kind == BackupKind.Otomatik)
            .Skip(keepCount)
            .ToList();

        var deleted = 0;
        foreach (var backup in obsolete)
        {
            if (TryDelete(backup.FilePath))
            {
                deleted++;
            }
        }

        return deleted;
    }

    private static async Task RequireColumnsAsync(SqliteConnection connection, string table,
        IEnumerable<string> expected, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info(\"{table.Replace("\"", "\"\"")}\");";
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) columns.Add(reader.GetString(1));
        var missing = expected.Where(name => !columns.Contains(name)).ToList();
        if (missing.Count > 0)
            throw new InvalidOperationException($"Yedek yapısı uyumsuz: {table} içinde {string.Join(", ", missing)} eksik.");
    }

    private static async Task ValidateStartupAsync(string path, CancellationToken cancellationToken)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={path};Pooling=False").Options;
        using (var context = new AppDbContext(options))
        {
            await DatabaseInitializer.InitializeAsync(context);
            await using var connection = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
            await connection.OpenAsync(cancellationToken);
            foreach (var entity in context.Model.GetEntityTypes())
            {
                var table = entity.GetTableName();
                if (table == null) continue;
                var identifier = Microsoft.EntityFrameworkCore.Metadata.StoreObjectIdentifier.Table(table, entity.GetSchema());
                await RequireColumnsAsync(connection, table,
                    entity.GetProperties().Select(p => p.GetColumnName(identifier)).OfType<string>(), cancellationToken);
            }
            // Exercise the same basic reads as startup, without user data or UI.
            await context.Users.AsNoTracking().Take(1).ToListAsync(cancellationToken);
            await context.Products.AsNoTracking().Take(1).ToListAsync(cancellationToken);
        }
    }

    private static async Task CreateSnapshotAsync(
        string databasePath,
        string targetPath,
        CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection($"Data Source={databasePath}");
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        // VACUUM INTO hedef dosyayı kendisi oluşturur; mevcut dosyanın üzerine yazmaz.
        command.CommandText = $"VACUUM INTO '{targetPath.Replace("'", "''")}';";
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<long> ScalarAsync(
        SqliteConnection connection,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(
            await command.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture);
    }

    private static string BuildUniquePath(string directory, BackupKind kind, DateTime now)
    {
        var prefix = kind switch
        {
            BackupKind.Otomatik => "kasappos-oto",
            BackupKind.Manuel => "kasappos-manuel",
            _ => "kasappos-guvenlik"
        };

        var baseName = $"{prefix}-{now:yyyyMMdd-HHmmss}";
        var path = Path.Combine(directory, baseName + ".db");
        var counter = 2;
        while (File.Exists(path))
        {
            path = Path.Combine(directory, $"{baseName}-{counter}.db");
            counter++;
        }

        return path;
    }

    private static BackupKind ParseKind(string fileName)
    {
        var match = NameRegex.Match(fileName);
        if (!match.Success)
        {
            return BackupKind.Manuel;
        }

        return match.Groups["kind"].Value.ToLowerInvariant() switch
        {
            "oto" => BackupKind.Otomatik,
            "guvenlik" => BackupKind.GeriYuklemeOncesi,
            _ => BackupKind.Manuel
        };
    }

    private static DateTime? ParseCreatedAt(string fileName)
    {
        var match = NameRegex.Match(Path.GetFileName(fileName));
        if (!match.Success)
        {
            return null;
        }

        return DateTime.TryParseExact(
            match.Groups["stamp"].Value,
            "yyyyMMdd-HHmmss",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var value)
            ? value
            : null;
    }

    private static void RemoveSidecarFiles(string databasePath)
    {
        foreach (var suffix in new[] { "-wal", "-shm", "-journal" })
        {
            TryDelete(databasePath + suffix);
        }
    }

    private static bool TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
                return true;
            }
        }
        catch
        {
            // Kilitli dosya; sonraki denemede silinir.
        }

        return false;
    }
}
