using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using KasapPOS.Core;
using KasapPOS.WPF.Services;

namespace KasapPOS.WPF.Views;

public partial class ProductEditWindow : Window
{
    private static readonly Brush ValidStatusBrush = CreateBrush(0x16, 0x65, 0x34);
    private static readonly Brush InvalidStatusBrush = CreateBrush(0xB9, 0x1C, 0x1C);
    private static readonly Brush MutedStatusBrush = CreateBrush(0x64, 0x74, 0x8B);

    public ProductEditWindow(IEnumerable<Category> categories, Product? product = null)
    {
        InitializeComponent();

        Categories = new ObservableCollection<Category>(categories);
        Units = new ObservableCollection<UnitOption>
        {
            new() { Value = ProductUnit.Kilogram, Name = "Kilogram (kg)" },
            new() { Value = ProductUnit.Adet, Name = "Adet" }
        };

        Product = product == null
            ? new Product
            {
                Unit = ProductUnit.Kilogram,
                IsActive = true,
                MinStockLevel = 0
            }
            : new Product
            {
                Id = product.Id,
                Name = product.Name,
                Description = product.Description,
                CategoryId = product.CategoryId,
                ProductCode = product.ProductCode,
                PLUCode = product.PLUCode,
                Barcode = product.Barcode,
                Unit = product.Unit,
                PurchasePrice = product.PurchasePrice,
                SalesPrice = product.SalesPrice,
                VatRate = product.VatRate,
                StockQuantity = product.StockQuantity,
                MinStockLevel = product.MinStockLevel,
                ShelfLifeDays = product.ShelfLifeDays,
                Ingredients = product.Ingredients,
                IsActive = product.IsActive
            };

        if (Product.CategoryId <= 0 && Categories.Count > 0)
        {
            Product.CategoryId = Categories[0].Id;
        }

        if (product != null)
        {
            TitleText.Text = "Ürünü Düzenle";
            Title = $"Ürünü Düzenle - {product.Name}";
        }

        DataContext = this;
        UpdateBarcodePreview();
    }

    public Product Product { get; }
    public Product? Result { get; private set; }
    public ObservableCollection<Category> Categories { get; }
    public ObservableCollection<UnitOption> Units { get; }

    private void BarcodeTextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateBarcodePreview();
    }

    private void UpdateBarcodePreview()
    {
        if (TxtBarcodeStatus == null)
        {
            return;
        }

        var barcode = (TxtBarcode.Text ?? string.Empty).Trim();
        var isValid = BarcodeDrawing.IsValidEan13(barcode);
        var image = isValid ? BarcodeDrawing.CreateEan13(barcode, 204, 52) : null;

        BarcodePreviewImage.Source = image;
        BarcodePreviewImage.Visibility = image == null ? Visibility.Collapsed : Visibility.Visible;
        TxtBarcodePlaceholder.Visibility = image == null ? Visibility.Visible : Visibility.Collapsed;
        TxtBarcodePreviewText.Text = isValid
            ? ServiceLocator.BarcodeService.FormatBarcode(barcode)
            : string.Empty;

        if (isValid)
        {
            TxtBarcodeStatus.Text = "Geçerli EAN-13";
            TxtBarcodeStatus.Foreground = ValidStatusBrush;
            TxtBarcodeHint.Text = "Bu barkod satışta ve etiketlerde kullanılacak.";
        }
        else if (barcode.Length == 0)
        {
            TxtBarcodeStatus.Text = "Barkod boş";
            TxtBarcodeStatus.Foreground = MutedStatusBrush;
            TxtBarcodeHint.Text = "Kaydettiğinde otomatik üretilir. Hemen görmek için “Barkod Üret”e bas.";
        }
        else
        {
            TxtBarcodeStatus.Text = "Geçersiz EAN-13";
            TxtBarcodeStatus.Foreground = InvalidStatusBrush;
            TxtBarcodeHint.Text = "13 hane ve doğru kontrol hanesi gerekir. “Barkod Üret” ile yenisini oluşturabilirsin.";
        }
    }

    private static Brush CreateBrush(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }

    private void GenerateBarcode_Click(object sender, RoutedEventArgs e)
    {
        var barcode = ServiceLocator.BarcodeService.GenerateEan13("869");
        TxtBarcode.Text = barcode;
        TxtBarcode.Focus();
        TxtBarcode.CaretIndex = TxtBarcode.Text.Length;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        SaveButton.Focus();

        if (string.IsNullOrWhiteSpace(Product.Name))
        {
            NotificationService.Show("Ürün adı zorunludur.", "Eksik Bilgi",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            TxtName.Focus();
            return;
        }

        if (Product.CategoryId <= 0)
        {
            NotificationService.Show("Kategori seçilmelidir.", "Eksik Bilgi",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (Product.SalesPrice <= 0)
        {
            NotificationService.Show("Satış fiyatı sıfırdan büyük olmalıdır.", "Geçersiz Fiyat",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (Product.SalesPrice < Product.PurchasePrice)
        {
            NotificationService.Show("Satış fiyatı alış fiyatından düşük olamaz.", "Geçersiz Fiyat",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (Product.StockQuantity < 0 || Product.MinStockLevel < 0)
        {
            NotificationService.Show("Stok ve kritik stok değerleri negatif olamaz.", "Geçersiz Stok",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (Product.VatRate < 0 || Product.VatRate > 100)
        {
            NotificationService.Show("KDV oranı 0 ile 100 arasında olmalıdır.", "Geçersiz KDV",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (Product.ShelfLifeDays is < 0 or > 3650)
        {
            NotificationService.Show("Raf ömrü 0 ile 3650 gün arasında olmalıdır. Boş bırakılırsa etiket tarihi elle seçilir.",
                "Geçersiz Raf Ömrü", MessageBoxButton.OK, MessageBoxImage.Warning);
            TxtShelfLife.Focus();
            return;
        }

        if (Product.Ingredients?.Trim().Length > 500)
        {
            NotificationService.Show("İçerik bilgisi 500 karakterden uzun olamaz.", "Geçersiz İçerik",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var barcode = Product.Barcode?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(barcode) && !ServiceLocator.BarcodeService.IsValidEan13(barcode))
        {
            NotificationService.Show("Barkod 13 haneli ve geçerli bir EAN-13 olmalıdır.\nBoş bırakırsanız otomatik üretilir.",
                "Geçersiz Barkod", MessageBoxButton.OK, MessageBoxImage.Warning);
            TxtBarcode.Focus();
            return;
        }

        Product.Barcode = barcode;
        Product.ProductCode = Product.ProductCode?.Trim() ?? string.Empty;
        Product.PLUCode = string.IsNullOrWhiteSpace(Product.PLUCode) ? null : Product.PLUCode.Trim();
        Product.Description = string.IsNullOrWhiteSpace(Product.Description) ? null : Product.Description.Trim();
        Product.Ingredients = string.IsNullOrWhiteSpace(Product.Ingredients) ? null : Product.Ingredients.Trim();
        Product.Name = Product.Name.Trim();

        Result = Product;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}

public class UnitOption
{
    public ProductUnit Value { get; set; }
    public string Name { get; set; } = string.Empty;
}
