using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using KasapPOS.Core;
using KasapPOS.WPF.Helpers;
using KasapPOS.WPF.Services;

namespace KasapPOS.WPF.Views;

public partial class LabelPrintWindow : Window
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    private readonly Product _product;
    private readonly LabelPrintSettings _settings;
    private bool _isReady, _isPrinting;

    public LabelPrintWindow(Product product, IReadOnlyDictionary<string, string?> settings, IReadOnlyList<StockLot>? lots = null)
    {
        InitializeComponent();

        _product = product ?? throw new ArgumentNullException(nameof(product));
        _settings = LabelPrintSettings.From(settings);

        Title = $"Etiket Yazdır - {product.Name}";
        TxtProductName.Text = product.Name;

        var category = product.Category?.Name;
        var infoParts = new List<string> { $"Barkod: {product.Barcode}" };
        if (!string.IsNullOrWhiteSpace(product.PLUCode))
        {
            infoParts.Add($"PLU: {product.PLUCode}");
        }

        if (!string.IsNullOrWhiteSpace(category))
        {
            infoParts.Add(category);
        }

        TxtProductInfo.Text = string.Join(" • ", infoParts);
        TxtUnitLabel.Text = product.Unit == ProductUnit.Kilogram ? "kg" : "adet";
        TxtUnitPrice.Text = product.Unit == ProductUnit.Kilogram
            ? $"{product.SalesPrice.ToString("N2", Tr)} ₺ / kg"
            : $"{product.SalesPrice.ToString("N2", Tr)} ₺ / adet";

        TxtQuantity.Text = "1";
        TxtCopies.Text = "1";
        CmbLot.ItemsSource = (lots ?? []).Where(l => l.ProductId == product.Id && StockLotRules.IsSellable(l, DateTime.Today))
            .OrderBy(l => l.ExpiresOn ?? DateTime.MaxValue).ThenBy(l => l.Id).ToList();
        CmbLot.SelectedIndex = 0;
        ApplySelectedLot();

        TxtIngredients.Text = string.IsNullOrWhiteSpace(product.Ingredients)
            ? "İçerik bilgisi tanımlı değil; etikette içerik satırı gösterilmez."
            : $"İçerik: {product.Ingredients}";

        TxtLabelSize.Text = $"{_settings.WidthMm:0.#} × {_settings.HeightMm:0.#} mm";
        TxtPrinterInfo.Text = string.IsNullOrWhiteSpace(_settings.PrinterName)
            ? "Etiket yazıcısı seçilmemiş. Yazdırırken Windows yazdırma penceresi açılır; kalıcı seçim için Ayarlar > Etiket Yazdırma bölümünü kullanın."
            : $"Etiket yazıcısı: {_settings.PrinterName}";

        _isReady = true;
        UpdatePreview();
    }

    private void ApplySelectedLot()
    {
        var lot = CmbLot.SelectedItem as StockLot;
        DpExpiry.SelectedDate = lot?.ExpiresOn?.Date;
        TxtLotInfo.Text = lot == null ? "Etiketlenecek uygun parti bulunamadı." :
            $"Parti #{lot.Id} • Kalan: {lot.RemainingQuantity:N3} • STT: {(lot.ExpiresOn.HasValue ? lot.ExpiresOn.Value.ToString("dd.MM.yyyy") : "Bilinmiyor")}";
        ShelfLifeWarning.Visibility = lot?.ExpiresOn == null ? Visibility.Visible : Visibility.Collapsed;
    }
    private void Lot_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_isReady) return;
        ApplySelectedLot(); UpdatePreview();
    }

    private void PreviewInput_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_isReady)
        {
            return;
        }

        UpdatePreview();
    }

    private void PreviewDate_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!_isReady)
        {
            return;
        }

        UpdatePreview();
    }

    private void UpdatePreview()
    {
        try
        {
            UpdatePreviewCore();
        }
        catch (ArgumentException ex)
        {
            PreviewHost.Child = null;
            TxtTotalPrice.Text = "—";
            TxtBarcodeInfo.Text = "Etiket oluşturulamadı";
            TxtBarcodeWarning.Text = ex.Message;
            BarcodeWarning.Visibility = Visibility.Visible;
        }
    }

    private void UpdatePreviewCore()
    {
        var quantity = InputParser.ParseDecimal(TxtQuantity.Text);
        if (quantity <= 0)
        {
            quantity = 1;
        }

        var expiry = (CmbLot.SelectedItem as StockLot)?.ExpiresOn?.Date;
        var data = BuildLabelData(quantity, expiry, out var isScaleBarcode);
        var barcodeValid = BarcodeDrawing.IsValidEan13(data.Barcode);
        var scaleBarcodeExpected =
            _product.Unit == ProductUnit.Kilogram && !string.IsNullOrWhiteSpace(_product.PLUCode);

        TxtTotalPrice.Text = data.TotalPrice.ToString("N2", Tr) + " ₺";
        TxtBarcodeInfo.Text = isScaleBarcode
            ? $"Etiket barkodu (terazi): {data.Barcode}"
            : $"Etiket barkodu (sabit): {data.Barcode}";

        string? warning = null;
        if (!barcodeValid)
        {
            warning =
                "Bu ürünün geçerli bir EAN-13 barkodu yok. Etiket yazdırmadan önce ürünü düzenleyip barkod üretin; " +
                "aksi halde barkod okuyucu etiketi tanımaz.";
        }
        else if (scaleBarcodeExpected && !isScaleBarcode)
        {
            warning =
                "Terazi barkodu üretilemedi; etikette sabit ürün barkodu kullanılıyor. " +
                "PLU kodunu ve Ayarlar > Terazi barkodu formatını kontrol edin.";
        }

        BarcodeWarning.Visibility = warning == null ? Visibility.Collapsed : Visibility.Visible;
        if (warning != null)
        {
            TxtBarcodeWarning.Text = warning;
        }

        PreviewHost.Width = _settings.WidthDip;
        PreviewHost.Height = _settings.HeightDip;
        PreviewHost.Child = LabelVisualBuilder.Build(data);
    }

    private LabelData BuildLabelData(decimal quantity, DateTime? expiry, out bool isScaleBarcode)
    {
        var totalPrice = Math.Round(quantity * _product.SalesPrice, 2);
        var barcode = LabelBarcodeResolver.Resolve(
            _product, quantity, totalPrice, _settings, out isScaleBarcode);

        return new LabelData
        {
            CompanyName = _settings.CompanyName,
            ProductName = _product.Name,
            Ingredients = _product.Ingredients,
            Barcode = barcode,
            IsScaleBarcode = isScaleBarcode,
            PluCode = _product.PLUCode,
            IsWeighed = _product.Unit == ProductUnit.Kilogram,
            Quantity = Math.Round(quantity, 3),
            UnitPrice = _product.SalesPrice,
            TotalPrice = Math.Round(quantity * _product.SalesPrice, 2),
            StockLotId = (CmbLot.SelectedItem as StockLot)?.Id,
            ExpiryDate = expiry
        };
    }

    private async void Print_Click(object sender, RoutedEventArgs e)
    {
        await PrintLabelAsync(showDialog: false);
    }

    private async void SelectPrinter_Click(object sender, RoutedEventArgs e)
    {
        await PrintLabelAsync(showDialog: true);
    }

    private async Task PrintLabelAsync(bool showDialog)
    {
        if (_isPrinting) return;
        if (!TryBuildLabel(out var data, out var copies))
        {
            return;
        }

        _isPrinting = true; BtnPrintLabel.IsEnabled = false; BtnSelectLabelPrinter.IsEnabled = false;
        try
        {
            var live = await ServiceLocator.RunAsync(uow => uow.StockLots.GetByIdAsync(data.StockLotId!.Value));
            var expiry = LabelStockRules.Validate(_product, live, data.Quantity, copies, DateTime.Today);
            if (expiry != data.ExpiryDate) throw new InvalidOperationException("Parti bilgisi değişmiş. Listeyi yenileyin.");
            var printerDialogNeeded = showDialog || string.IsNullOrWhiteSpace(_settings.PrinterName);

            if (!LabelPrintService.Print(data, copies, _settings, printerDialogNeeded))
            {
                TxtStatus.Text = "Yazdırma iptal edildi.";
                return;
            }

            TxtStatus.Text = $"{copies} kopya yazdırıldı: {DateTime.Now:HH:mm:ss}";
        }
        catch (Exception ex)
        {
            NotificationService.Show(
                $"Etiket yazdırılamadı:\n{ex.Message}\n\n" +
                "Yazıcının açık ve doğru etiket boyutunu desteklediğinden emin olun. " +
                "\"Yazıcı Seçerek Yazdır\" ile başka bir yazıcı deneyebilirsiniz.",
                "Yazdırma Hatası",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally { _isPrinting = false; BtnPrintLabel.IsEnabled = true; BtnSelectLabelPrinter.IsEnabled = true; }
    }

    private bool TryBuildLabel(out LabelData data, out int copies)
    {
        data = null!;
        copies = 0;

        var quantity = InputParser.ParseDecimal(TxtQuantity.Text);
        if (quantity <= 0)
        {
            NotificationService.Show("Miktar sıfırdan büyük olmalıdır.", "Geçersiz Miktar",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            TxtQuantity.Focus();
            return false;
        }

        if (quantity > 10000)
        {
            NotificationService.Show("Miktar 10.000'den büyük olamaz.", "Geçersiz Miktar",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            TxtQuantity.Focus();
            return false;
        }

        if (_product.Unit == ProductUnit.Adet && quantity != Math.Floor(quantity))
        {
            NotificationService.Show("Adet birimli ürünlerde miktar tam sayı olmalıdır.", "Geçersiz Miktar",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            TxtQuantity.Focus();
            return false;
        }

        if (!int.TryParse(TxtCopies.Text.Trim(), out copies) || copies < 1 || copies > 200)
        {
            NotificationService.Show("Kopya sayısı 1 ile 200 arasında tam sayı olmalıdır.", "Geçersiz Kopya",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            TxtCopies.Focus();
            return false;
        }

        DateTime expiry;
        try { expiry = LabelStockRules.Validate(_product, CmbLot.SelectedItem as StockLot, quantity, copies, DateTime.Today); }
        catch (ArgumentException ex)
        {
            NotificationService.Show(ex.Message, "Parti / STT kontrolü", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        var totalPrice = Math.Round(quantity * _product.SalesPrice, 2);
        string barcode;
        try
        {
            barcode = LabelBarcodeResolver.Resolve(
                _product, quantity, totalPrice, _settings, out _);
        }
        catch (ArgumentException ex)
        {
            NotificationService.Show(ex.Message, "Etiket oluşturulamadı",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        if (!BarcodeDrawing.IsValidEan13(barcode))
        {
            NotificationService.Show(
                "Ürünün geçerli bir EAN-13 barkodu yok. Etiket yazdırmadan önce ürünü düzenleyip barkod üretin.",
                "Geçersiz Barkod",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return false;
        }

        data = BuildLabelData(quantity, expiry, out _);
        return true;
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
