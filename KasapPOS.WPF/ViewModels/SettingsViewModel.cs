using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Printing;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using KasapPOS.Core;
using KasapPOS.Services;
using KasapPOS.WPF.Helpers;
using KasapPOS.WPF.Services;

namespace KasapPOS.WPF.ViewModels;

public class SettingsViewModel : ViewModelBase
{
    private static readonly Regex ScaleTokenRegex = new(
        @"\{(PLU|WEIGHT|PRICE|FILLER):(\d+)\}",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private string _companyName = "KasapPOS";
    private string _companyAddress = string.Empty;
    private string _companyPhone = string.Empty;
    private string _receiptFooter = "Bizi tercih ettiğiniz için teşekkürler.";
    private bool _autoPrintReceipt;
    private string _selectedPrinter = string.Empty;
    private string _scalePrefix = "2";
    private string _scaleFormat = "{PLU:6}{WEIGHT:5}";
    private string _scaleWeightUnit = "g";
    private string _scalePreview = string.Empty;
    private string _labelWidthMmText = "50";
    private string _labelHeightMmText = "30";
    private string _labelPrinterName = string.Empty;
    private string _cashierDiscountLimitText = "10";
    private string _statusText = string.Empty;
    private string _supportStatusText = string.Empty;

    public SettingsViewModel()
    {
        SaveCommand = new RelayCommand(async _ => await SaveAsync());
        ReloadCommand = new RelayCommand(async _ => await LoadAsync());
        TestScaleCommand = new RelayCommand(_ => UpdateScalePreview());
        CreateSupportBundleCommand = new RelayCommand(async _ => await CreateSupportBundleAsync());
        OpenSupportFolderCommand = new RelayCommand(_ => OpenSupportFolder());

        Printers = new ObservableCollection<string>();
        ScaleWeightUnits = new ObservableCollection<string> { "g", "kg" };

        _ = LoadAsync();
    }

    public ObservableCollection<string> Printers { get; }
    public ObservableCollection<string> ScaleWeightUnits { get; }
    private bool _scaleAutoDetect = true;
    public bool ScaleAutoDetect
    {
        get => _scaleAutoDetect;
        set => SetProperty(ref _scaleAutoDetect, value);
    }

    public ICommand SaveCommand { get; }
    public ICommand ReloadCommand { get; }
    public ICommand TestScaleCommand { get; }
    public ICommand CreateSupportBundleCommand { get; }
    public ICommand OpenSupportFolderCommand { get; }

    public string CompanyName
    {
        get => _companyName;
        set => SetProperty(ref _companyName, value);
    }

    public string CompanyAddress
    {
        get => _companyAddress;
        set => SetProperty(ref _companyAddress, value);
    }

    public string CompanyPhone
    {
        get => _companyPhone;
        set => SetProperty(ref _companyPhone, value);
    }

    public string ReceiptFooter
    {
        get => _receiptFooter;
        set => SetProperty(ref _receiptFooter, value);
    }

    public bool AutoPrintReceipt
    {
        get => _autoPrintReceipt;
        set => SetProperty(ref _autoPrintReceipt, value);
    }

    public string SelectedPrinter
    {
        get => _selectedPrinter;
        set => SetProperty(ref _selectedPrinter, value);
    }

    public string ScalePrefix
    {
        get => _scalePrefix;
        set
        {
            if (SetProperty(ref _scalePrefix, value))
            {
                UpdateScalePreview();
            }
        }
    }

    public string ScaleFormat
    {
        get => _scaleFormat;
        set
        {
            if (SetProperty(ref _scaleFormat, value))
            {
                UpdateScalePreview();
            }
        }
    }

    public string ScaleWeightUnit
    {
        get => _scaleWeightUnit;
        set
        {
            if (SetProperty(ref _scaleWeightUnit, value))
            {
                UpdateScalePreview();
            }
        }
    }

    public string ScalePreview
    {
        get => _scalePreview;
        private set => SetProperty(ref _scalePreview, value);
    }

    public string LabelWidthMmText
    {
        get => _labelWidthMmText;
        set => SetProperty(ref _labelWidthMmText, value);
    }

    public string LabelHeightMmText
    {
        get => _labelHeightMmText;
        set => SetProperty(ref _labelHeightMmText, value);
    }

    public string LabelPrinterName
    {
        get => _labelPrinterName;
        set => SetProperty(ref _labelPrinterName, value);
    }

    public string CashierDiscountLimitText
    {
        get => _cashierDiscountLimitText;
        set => SetProperty(ref _cashierDiscountLimitText, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public string AppVersionText => AppInfo.VersionDisplay;

    public string DatabasePathText => AppInfo.DatabasePath;

    public string BackupFolderText => AppInfo.BackupDirectory;

    public string SupportFolderText => AppInfo.SupportDirectory;

    public string LogPathText => AppInfo.LogPath;

    public string SupportStatusText
    {
        get => _supportStatusText;
        private set => SetProperty(ref _supportStatusText, value);
    }

    private async Task CreateSupportBundleAsync()
    {
        try
        {
            SupportStatusText = "Destek paketi oluşturuluyor...";
            var info = await new SupportBundleService(appVersion: AppInfo.Version).CreateAsync();
            SupportStatusText = $"Destek paketi oluşturuldu: {info.FilePath}";
            NotificationService.Show(
                "Destek paketi oluşturuldu. Bu dosyayı teknik destek ekibine gönderebilirsiniz.\n\n" +
                $"{info.FilePath}\n\n" +
                "Müşteri veritabanı dosyası gizlilik nedeniyle pakete eklenmedi.",
                "Destek Paketi Hazır",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            SupportStatusText = $"Destek paketi oluşturulamadı: {ex.Message}";
            NotificationService.Show(
                $"Destek paketi oluşturulamadı:\n{ex.Message}",
                "Destek Paketi Hatası",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void OpenSupportFolder()
    {
        try
        {
            Directory.CreateDirectory(AppInfo.SupportDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{AppInfo.SupportDirectory}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            SupportStatusText = $"Destek klasörü açılamadı: {ex.Message}";
        }
    }

    private async Task LoadAsync()
    {
        try
        {
            var settings = await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateSettingsService(uow).GetAllAsync());

            CompanyName = Get(settings, "CompanyName", "KasapPOS");
            CompanyAddress = Get(settings, "CompanyAddress", string.Empty);
            CompanyPhone = Get(settings, "CompanyPhone", string.Empty);
            ReceiptFooter = Get(settings, "ReceiptFooter", "Bizi tercih ettiğiniz için teşekkürler.");
            AutoPrintReceipt = Get(settings, "AutoPrintReceipt", "false")
                .Equals("true", StringComparison.OrdinalIgnoreCase);
            SelectedPrinter = Get(settings, "ReceiptPrinterName", string.Empty);
            ScalePrefix = Get(settings, "ScaleBarcodePrefix", "2");
            ScaleFormat = Get(settings, "ScaleBarcodeFormat", "{PLU:6}{WEIGHT:5}");
            ScaleWeightUnit = Get(settings, "ScaleWeightUnit", "g");
            ScaleAutoDetect = Get(settings, "ScaleAutoDetect", "true").Equals("true", StringComparison.OrdinalIgnoreCase);
            LabelWidthMmText = Get(settings, "LabelWidthMm", "50");
            LabelHeightMmText = Get(settings, "LabelHeightMm", "30");
            LabelPrinterName = Get(settings, "LabelPrinterName", string.Empty);
            CashierDiscountLimitText = Get(settings, "CashierDiscountLimitPercent", "10");

            LoadPrinters();
            UpdateScalePreview();
            StatusText = string.Empty;
        }
        catch (Exception ex)
        {
            StatusText = $"Ayarlar yüklenemedi: {ex.Message}";
        }
    }

    private async Task SaveAsync()
    {
        var validationError = Validate();
        if (validationError != null)
        {
            NotificationService.Show(validationError, "Geçersiz Ayar", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var values = new Dictionary<string, string?>
            {
                ["CompanyName"] = CompanyName.Trim(),
                ["CompanyAddress"] = CompanyAddress.Trim(),
                ["CompanyPhone"] = CompanyPhone.Trim(),
                ["ReceiptFooter"] = ReceiptFooter.Trim(),
                ["AutoPrintReceipt"] = AutoPrintReceipt ? "true" : "false",
                ["ReceiptPrinterName"] = SelectedPrinter?.Trim() ?? string.Empty,
                ["ScaleBarcodePrefix"] = ScalePrefix.Trim(),
                ["ScaleBarcodeFormat"] = ScaleFormat.Trim(),
                ["ScaleWeightUnit"] = ScaleWeightUnit,
                ["ScaleAutoDetect"] = ScaleAutoDetect ? "true" : "false",
                ["LabelWidthMm"] = InputParser.ParseDecimal(LabelWidthMmText)
                    .ToString("0.##", CultureInfo.InvariantCulture),
                ["LabelHeightMm"] = InputParser.ParseDecimal(LabelHeightMmText)
                    .ToString("0.##", CultureInfo.InvariantCulture),
                ["LabelPrinterName"] = LabelPrinterName?.Trim() ?? string.Empty,
                ["CashierDiscountLimitPercent"] = InputParser.ParseDecimal(CashierDiscountLimitText)
                    .ToString("0.##", CultureInfo.InvariantCulture)
            };

            await ServiceLocator.RunAsync(async uow =>
            {
                var service = ServiceLocator.CreateSettingsService(uow);
                await uow.ExecuteInTransactionAsync(async () =>
                {
                    foreach (var pair in values)
                        await service.SetAsync(pair.Key, pair.Value);
                });
            });

            StatusText = $"Ayarlar kaydedildi: {DateTime.Now:HH:mm:ss}";
            UpdateScalePreview();
            NotificationService.Show(
                "Ayarlar kaydedildi. Yeni fişler ve terazi barkodu okumaları bu ayarları kullanır.",
                "İşlem Başarılı",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Ayarlar kaydedilemedi:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private string? Validate()
    {
        if (string.IsNullOrWhiteSpace(CompanyName))
        {
            return "Şirket adı boş olamaz.";
        }

        if (CompanyName.Trim().Length > 150)
        {
            return "Şirket adı 150 karakterden uzun olamaz.";
        }

        var prefix = ScalePrefix?.Trim() ?? string.Empty;
        if (prefix.Length == 0)
        {
            return "Terazi barkodu öneki boş olamaz.";
        }

        if (!prefix.All(char.IsDigit))
        {
            return "Terazi barkodu öneki yalnızca rakamlardan oluşmalıdır.";
        }

        var format = ScaleFormat?.Trim() ?? string.Empty;
        var matches = ScaleTokenRegex.Matches(format);
        if (matches.Count == 0)
        {
            return "Terazi formatı en az PLU ve ağırlık/fiyat alanı içermelidir. Örnek: {PLU:6}{WEIGHT:5}";
        }

        var covered = 0;
        foreach (Match match in matches)
        {
            covered += int.Parse(match.Groups[2].Value);
        }

        if (format.Length != matches.Cast<Match>().Sum(m => m.Length))
        {
            return "Terazi formatında tanımsız karakter bulunuyor. Yalnızca {PLU:6} gibi alanlar kullanılabilir.";
        }

        if (!format.Contains("{PLU:", StringComparison.OrdinalIgnoreCase))
        {
            return "Terazi formatında PLU alanı bulunmalıdır.";
        }

        if (!format.Contains("{WEIGHT:", StringComparison.OrdinalIgnoreCase) &&
            !format.Contains("{PRICE:", StringComparison.OrdinalIgnoreCase))
        {
            return "Terazi formatında WEIGHT veya PRICE alanı bulunmalıdır.";
        }

        var dataLength = prefix.Length + covered;
        if (dataLength != 12)
        {
            return $"Terazi barkodu toplam 13 hane olmalıdır (önek + alanlar + kontrol hanesi). " +
                   $"Şu an önek {prefix.Length} + alanlar {covered} = {dataLength} hane; 12 olmalıdır.";
        }

        if (ScaleWeightUnit != "g" && ScaleWeightUnit != "kg")
        {
            return "Ağırlık birimi 'g' veya 'kg' olmalıdır.";
        }

        var labelWidth = InputParser.ParseDecimal(LabelWidthMmText);
        if (labelWidth < 20 || labelWidth > 200)
        {
            return "Etiket genişliği 20 ile 200 mm arasında olmalıdır. Örnek: 50.";
        }

        var labelHeight = InputParser.ParseDecimal(LabelHeightMmText);
        if (labelHeight < 10 || labelHeight > 200)
        {
            return "Etiket yüksekliği 10 ile 200 mm arasında olmalıdır. Örnek: 30.";
        }

        if (string.IsNullOrWhiteSpace(CashierDiscountLimitText))
        {
            return "Kasiyer indirim limiti boş olamaz. İndirim yapılamayacaksa 0 girin.";
        }

        var discountLimit = InputParser.ParseDecimal(CashierDiscountLimitText);
        if (discountLimit < 0 || discountLimit > 100)
        {
            return "Kasiyer indirim limiti 0 ile 100 arasında olmalıdır. Örnek: 10.";
        }

        return null;
    }

    private void UpdateScalePreview()
    {
        try
        {
            var prefix = string.IsNullOrWhiteSpace(ScalePrefix) ? "2" : ScalePrefix.Trim();
            var format = string.IsNullOrWhiteSpace(ScaleFormat) ? "{PLU:6}{WEIGHT:5}" : ScaleFormat.Trim();
            var unit = string.IsNullOrWhiteSpace(ScaleWeightUnit) ? "g" : ScaleWeightUnit;

            var matches = ScaleTokenRegex.Matches(format);
            if (matches.Count == 0)
            {
                ScalePreview = "Önizleme için geçerli bir format girin.";
                return;
            }

            var data = string.Empty;
            foreach (Match match in matches)
            {
                var token = match.Groups[1].Value.ToUpperInvariant();
                var length = int.Parse(match.Groups[2].Value);
                data += token switch
                {
                    "PLU" => "1".PadLeft(length, '0'),
                    "WEIGHT" => "12345".PadLeft(length, '0')[^length..],
                    "PRICE" => "12345".PadLeft(length, '0')[^length..],
                    _ => new string('0', length)
                };
            }

            var first12 = prefix + data;
            if (first12.Length != 12 || first12.Any(c => !char.IsDigit(c)))
            {
                ScalePreview = "Önizleme: önek ve alan uzunluğu 12 hane olmalıdır.";
                return;
            }

            var barcodeService = ServiceLocator.CreateBarcodeService(prefix, format, unit);
            var barcode = first12 + barcodeService.CalculateCheckDigit(first12);
            var parsed = barcodeService.ParseVariableWeightBarcodes(barcode).FirstOrDefault();
            if (parsed == null)
            {
                ScalePreview = $"Örnek barkod: {barcode} (çözümlenemedi)";
                return;
            }

            var weightText = parsed.Weight.HasValue ? $" • {parsed.Weight.Value:N3} kg" : string.Empty;
            var priceText = parsed.Price.HasValue ? $" • {parsed.Price.Value:N2} ₺" : string.Empty;
            ScalePreview = $"Örnek: {barcode} → PLU {parsed.ProductCode}{weightText}{priceText}";
        }
        catch (Exception ex)
        {
            ScalePreview = $"Önizleme oluşturulamadı: {ex.Message}";
        }
    }

    private void LoadPrinters()
    {
        Printers.Clear();
        Printers.Add(string.Empty);
        try
        {
            using var server = new LocalPrintServer();
            foreach (var printer in server.GetPrintQueues(new[]
                     {
                         EnumeratedPrintQueueTypes.Local,
                         EnumeratedPrintQueueTypes.Connections
                     }))
            {
                Printers.Add(printer.FullName);
            }
        }
        catch
        {
            // Yazıcı listesi alınamazsa yalnızca varsayılan yazıcı seçeneği kalır.
        }
    }

    private static string Get(IReadOnlyDictionary<string, string?> settings, string key, string defaultValue)
    {
        return settings.TryGetValue(key, out var value) && value != null ? value : defaultValue;
    }
}
