using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using KasapPOS.Services;
using KasapPOS.WPF.Services;

namespace KasapPOS.WPF.ViewModels;

public class BackupViewModel : ViewModelBase
{
    private readonly BackupService _service = new();
    private bool _autoBackupEnabled = true;
    private string _secondaryPath = string.Empty;
    private string _retentionText = "30";
    private string _statusText = string.Empty;
    private bool _statusIsError;
    private bool _isBusy;
    private BackupListItem? _selectedBackup;

    public BackupViewModel()
    {
        BackupNowCommand = new RelayCommand(async _ => await CreateManualBackupAsync(null));
        BackupToFolderCommand = new RelayCommand(async _ => await CreateManualToFolderAsync());
        RestoreSelectedCommand = new RelayCommand(async _ => await RestoreAsync(SelectedBackup?.FilePath));
        RestoreFromFileCommand = new RelayCommand(async _ => await RestoreFromFileAsync());
        VerifySelectedCommand = new RelayCommand(async _ => await VerifySelectedAsync());
        OpenFolderCommand = new RelayCommand(_ => OpenBackupFolder());
        BrowseSecondaryCommand = new RelayCommand(_ => BrowseSecondaryFolder());
        SaveSettingsCommand = new RelayCommand(async _ => await SaveSettingsAsync());
        RefreshCommand = new RelayCommand(_ =>
        {
            RefreshList();
            LoadInfo();
            StatusText = "Yedek listesi yenilendi.";
            StatusIsError = false;
        });

        _ = LoadAsync();
    }

    public ObservableCollection<BackupListItem> Backups { get; } = new();

    public ICommand BackupNowCommand { get; }
    public ICommand BackupToFolderCommand { get; }
    public ICommand RestoreSelectedCommand { get; }
    public ICommand RestoreFromFileCommand { get; }
    public ICommand VerifySelectedCommand { get; }
    public ICommand OpenFolderCommand { get; }
    public ICommand BrowseSecondaryCommand { get; }
    public ICommand SaveSettingsCommand { get; }
    public ICommand RefreshCommand { get; }

    public string DatabasePathText => _service.DatabasePath;

    public string BackupDirectoryText => _service.BackupDirectory;

    public string DatabaseSizeText => FormatSize(_service.GetDatabaseSizeBytes());

    public string LastBackupText { get; private set; } = "Henüz yedek yok";

    public string LastBackupDetailText { get; private set; } = string.Empty;

    public string AutoBackupStateText { get; private set; } = string.Empty;

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public bool StatusIsError
    {
        get => _statusIsError;
        private set => SetProperty(ref _statusIsError, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public bool AutoBackupEnabled
    {
        get => _autoBackupEnabled;
        set => SetProperty(ref _autoBackupEnabled, value);
    }

    public string SecondaryPath
    {
        get => _secondaryPath;
        set => SetProperty(ref _secondaryPath, value);
    }

    public string RetentionText
    {
        get => _retentionText;
        set => SetProperty(ref _retentionText, value);
    }

    public BackupListItem? SelectedBackup
    {
        get => _selectedBackup;
        set => SetProperty(ref _selectedBackup, value);
    }

    private async Task LoadAsync()
    {
        try
        {
            var settings = await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateSettingsService(uow).GetAllAsync());

            AutoBackupEnabled = !settings.TryGetValue("AutoBackupEnabled", out var enabled) ||
                                !string.Equals(enabled, "false", StringComparison.OrdinalIgnoreCase);
            SecondaryPath = settings.TryGetValue("BackupSecondaryPath", out var secondary)
                ? secondary ?? string.Empty
                : string.Empty;
            RetentionText = settings.TryGetValue("BackupRetentionCount", out var retention) &&
                            !string.IsNullOrWhiteSpace(retention)
                ? retention
                : "30";

            RefreshList();
            LoadInfo();
            StatusIsError = false;
            StatusText = "Yedekleme ekranı hazır.";
        }
        catch (Exception ex)
        {
            SetError($"Yedekleme bilgileri yüklenemedi: {ex.Message}");
        }
    }

    private void RefreshList()
    {
        var selectedPath = SelectedBackup?.FilePath;
        Backups.Clear();
        foreach (var backup in _service.GetBackups())
        {
            Backups.Add(BackupListItem.From(backup));
        }

        SelectedBackup = Backups.FirstOrDefault(b =>
                             string.Equals(b.FilePath, selectedPath, StringComparison.OrdinalIgnoreCase)) ??
                         Backups.FirstOrDefault();
    }

    private void LoadInfo()
    {
        OnPropertyChanged(nameof(DatabaseSizeText));
        var latest = _service.GetLatestBackup();
        if (latest == null)
        {
            LastBackupText = "Henüz yedek yok";
            LastBackupDetailText = "İlk yedeği almak için 'Şimdi Yedek Al' butonunu kullanın.";
        }
        else
        {
            LastBackupText = $"{latest.CreatedAt:dd.MM.yyyy HH:mm} - {latest.FileName}";
            LastBackupDetailText =
                $"{FormatSize(latest.SizeBytes)} | {KindText(latest.Kind)} | {latest.FilePath}";
        }

        AutoBackupStateText = !AutoBackupEnabled
            ? "Otomatik yedek kapalı. Açtığınızda uygulama her gün ilk açılışta yedek alır."
            : _service.IsDailyBackupDue(DateTime.Now)
                ? "Bugünkü otomatik yedek henüz alınmadı; uygulama bir sonraki açılışta alacak."
                : "Bugünün yedeği alındı. Otomatik yedek her gün ilk açılışta çalışır.";
    }

    private async Task CreateManualBackupAsync(string? destinationDirectory)
    {
        if (IsBusy)
        {
            return;
        }

        try
        {
            IsBusy = true;
            StatusIsError = false;
            StatusText = "Yedek alınıyor, lütfen bekleyin...";

            var secondary = string.IsNullOrWhiteSpace(SecondaryPath)
                ? null
                : SecondaryPath.Trim();
            var info = await _service.CreateBackupAsync(
                BackupKind.Manuel,
                destinationDirectory,
                secondary);

            RefreshList();
            LoadInfo();
            var verification = await _service.VerifyAsync(info.FilePath);
            StatusText =
                $"Yedek alındı: {info.FileName} ({FormatSize(info.SizeBytes)}). {verification.Message}";
            if (!string.IsNullOrWhiteSpace(info.Warning))
            {
                StatusText += $" {info.Warning}";
            }

            StatusIsError = false;
            NotificationService.Show(
                $"Yedek başarıyla alındı ve doğrulandı.\n\nDosya: {info.FilePath}\n" +
                $"Boyut: {FormatSize(info.SizeBytes)}\n{verification.Message}" +
                (string.IsNullOrWhiteSpace(info.Warning) ? string.Empty : $"\n\nUyarı: {info.Warning}"),
                "Yedek Alındı",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            SetError($"Yedek alınamadı: {ex.Message}");
            NotificationService.Show($"Yedek alınamadı:\n{ex.Message}", "Yedekleme Hatası",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task CreateManualToFolderAsync()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Yedeğin kopyalanacağı klasörü seçin",
            Multiselect = false
        };

        if (dialog.ShowDialog() == true)
        {
            await CreateManualBackupAsync(dialog.FolderName);
        }
    }

    private async Task VerifySelectedAsync()
    {
        if (SelectedBackup == null)
        {
            NotificationService.Show("Doğrulamak için listeden bir yedek seçin.", "Yedek Seçilmedi",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            IsBusy = true;
            var result = await _service.VerifyAsync(SelectedBackup.FilePath);
            StatusIsError = !result.IsValid;
            StatusText = result.IsValid
                ? $"Yedek doğrulandı: {SelectedBackup.FileName}. {result.Message}"
                : $"Yedek geçersiz: {SelectedBackup.FileName}. {result.Message}";
            NotificationService.Show(
                result.IsValid
                    ? $"Yedek geçerli.\n\n{SelectedBackup.FileName}\n{result.Message}"
                    : $"Yedek kullanılamaz.\n\n{SelectedBackup.FileName}\n{result.Message}",
                result.IsValid ? "Yedek Doğrulandı" : "Geçersiz Yedek",
                MessageBoxButton.OK,
                result.IsValid ? MessageBoxImage.Information : MessageBoxImage.Error);
        }
        catch (Exception ex)
        {
            SetError($"Yedek doğrulanamadı: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RestoreFromFileAsync()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Geri yüklenecek yedek dosyasını seçin",
            Filter = "KasapPOS yedeği (*.db)|*.db|Tüm dosyalar (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog() == true)
        {
            await RestoreAsync(dialog.FileName);
        }
    }

    private async Task RestoreAsync(string? backupPath)
    {
        if (IsBusy)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(backupPath))
        {
            NotificationService.Show("Geri yüklemek için listeden bir yedek seçin.", "Yedek Seçilmedi",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var verification = await _service.VerifyAsync(backupPath);
        if (!verification.IsValid)
        {
            SetError($"Seçilen yedek kullanılamaz: {verification.Message}");
            NotificationService.Show(
                $"Seçilen dosya geçerli bir KasapPOS yedeği değil.\n\n{verification.Message}",
                "Geçersiz Yedek",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return;
        }

        if (!NotificationService.Confirm(
                "Yedekten Geri Yükle",
                "Seçilen yedek, mevcut veritabanının üzerine yazılacak.\n\n" +
                $"Dosya: {Path.GetFileName(backupPath)}\n" +
                $"Tarih: {File.GetLastWriteTime(backupPath):dd.MM.yyyy HH:mm}\n" +
                $"{verification.Message}\n\n" +
                "Mevcut verinin güvenlik kopyası alınacak. Devam edilsin mi?",
                "Geri Yükle",
                "Vazgeç",
                ConfirmTone.Dark))
        {
            return;
        }

        try
        {
            IsBusy = true;
            StatusIsError = false;
            StatusText = "Yedek geri yükleniyor...";
            var safety = await _service.RestoreAsync(backupPath, createSafetyBackup: true);

            StatusText = "Yedek geri yüklendi. Uygulama yeniden başlatılıyor.";
            NotificationService.Show(
                "Yedek başarıyla geri yüklendi ve veritabanı açılış kontrolünden geçti.\n\n" +
                $"Güvenlik kopyası: {safety?.FileName ?? "alınmadı"}\n\n" +
                "Uygulama birkaç saniye içinde yeniden başlatılacak.",
                "Geri Yükleme Tamamlandı",
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            // Başarı bildirimi kullanıcı tarafından okunabilsin diye yeniden
            // başlatmayı kısa süre geciktir; yeni süreç --restart ile mutex'i bekler.
            await Task.Delay(TimeSpan.FromSeconds(2.5));
            RestartApplication();
        }
        catch (Exception ex)
        {
            SetError($"Geri yükleme başarısız: {ex.Message}");
            NotificationService.Show(
                $"Geri yükleme tamamlanamadı. Mevcut veritabanı korunmaya çalışıldı.\n\n{ex.Message}",
                "Geri Yükleme Hatası",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void OpenBackupFolder()
    {
        try
        {
            Directory.CreateDirectory(_service.BackupDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{_service.BackupDirectory}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            SetError($"Yedek klasörü açılamadı: {ex.Message}");
        }
    }

    private void BrowseSecondaryFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "İkincil yedek konumunu seçin",
            Multiselect = false
        };

        if (dialog.ShowDialog() == true)
        {
            SecondaryPath = dialog.FolderName;
        }
    }

    private async Task SaveSettingsAsync()
    {
        if (!int.TryParse(RetentionText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var retention) ||
            retention is < 1 or > 365)
        {
            NotificationService.Show("Saklanacak otomatik yedek sayısı 1 ile 365 arasında olmalıdır.",
                "Geçersiz Ayar", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var secondary = SecondaryPath.Trim();
        if (!string.IsNullOrWhiteSpace(secondary))
        {
            try
            {
                Directory.CreateDirectory(secondary);
            }
            catch (Exception ex)
            {
                NotificationService.Show($"İkincil yedek klasörü oluşturulamadı:\n{ex.Message}",
                    "Geçersiz Konum", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        try
        {
            await ServiceLocator.RunAsync(async uow =>
            {
                var settings = ServiceLocator.CreateSettingsService(uow);
                await settings.SetAsync("AutoBackupEnabled", AutoBackupEnabled ? "true" : "false");
                await settings.SetAsync("BackupSecondaryPath", secondary);
                await settings.SetAsync("BackupRetentionCount", retention.ToString(CultureInfo.InvariantCulture));
            });

            StatusIsError = false;
            StatusText = $"Yedekleme ayarları kaydedildi: {DateTime.Now:HH:mm:ss}";
            LoadInfo();
            NotificationService.Show(
                "Yedekleme ayarları kaydedildi. Otomatik yedek, uygulamanın her gün ilk açılışında çalışır.",
                "Ayarlar Kaydedildi",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            SetError($"Yedekleme ayarları kaydedilemedi: {ex.Message}");
        }
    }

    private void RestartApplication()
    {
        try
        {
            var processPath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(processPath))
            {
                NotificationService.Show(
                    "Uygulama otomatik başlatılamadı. Lütfen KasapPOS'u kapatıp yeniden açın.",
                    "Yeniden Başlatma",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = processPath,
                Arguments = "--restart",
                WorkingDirectory = AppContext.BaseDirectory,
                UseShellExecute = true
            });
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            NotificationService.Show(
                $"Uygulama otomatik başlatılamadı:\n{ex.Message}\n\nLütfen KasapPOS'u kapatıp yeniden açın.",
                "Yeniden Başlatma",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void SetError(string message)
    {
        StatusIsError = true;
        StatusText = message;
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        if (bytes < 1024 * 1024)
        {
            return $"{bytes / 1024d:N1} KB";
        }

        return $"{bytes / (1024d * 1024d):N1} MB";
    }

    private static string KindText(BackupKind kind) => kind switch
    {
        BackupKind.Otomatik => "Otomatik",
        BackupKind.GeriYuklemeOncesi => "Güvenlik",
        _ => "Manuel"
    };
}

public class BackupListItem
{
    public string FilePath { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public DateTime CreatedAt { get; init; }
    public long SizeBytes { get; init; }
    public BackupKind Kind { get; init; }

    public string DateText => CreatedAt.ToString("dd.MM.yyyy HH:mm");

    public string KindText => Kind switch
    {
        BackupKind.Otomatik => "Otomatik",
        BackupKind.GeriYuklemeOncesi => "Güvenlik",
        _ => "Manuel"
    };

    public string SizeText => SizeBytes < 1024
        ? $"{SizeBytes} B"
        : SizeBytes < 1024 * 1024
            ? $"{SizeBytes / 1024d:N1} KB"
            : $"{SizeBytes / (1024d * 1024d):N1} MB";

    public static BackupListItem From(BackupInfo backup) => new()
    {
        FilePath = backup.FilePath,
        FileName = backup.FileName,
        CreatedAt = backup.CreatedAt,
        SizeBytes = backup.SizeBytes,
        Kind = backup.Kind
    };
}
