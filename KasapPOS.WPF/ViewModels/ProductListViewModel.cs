using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using KasapPOS.Core;
using KasapPOS.WPF.Views;
using KasapPOS.WPF.Services;

namespace KasapPOS.WPF.ViewModels;

public class ProductListViewModel : ViewModelBase
{
    public ProductListViewModel()
    {
        AddCommand = new RelayCommand(async _ => await AddProductAsync());
        EditCommand = new RelayCommand(async parameter => await EditProductAsync(parameter));
        PrintLabelCommand = new RelayCommand(async parameter => await PrintLabelAsync(parameter));
        DeleteCommand = new RelayCommand(async parameter => await DeleteProductAsync(parameter));
        RefreshCommand = new RelayCommand(async _ => await ReloadAsync());
        SearchCommand = new RelayCommand(async _ => await SearchProductsAsync());

        _ = LoadProductsAsync();
    }

    public ObservableCollection<ProductListItem> Products { get; } = new();

    private string _searchText = string.Empty;
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                _ = SearchProductsAsync();
            }
        }
    }

    private ProductListItem? _selectedProduct;
    public ProductListItem? SelectedProduct
    {
        get => _selectedProduct;
        set => SetProperty(ref _selectedProduct, value);
    }

    public bool HasProducts => Products.Count > 0;

    /// <summary>Kasiyer ürün/fiyat yönetemez; yalnızca görüntüleme ve etiket yazdırma yapabilir.</summary>
    public bool CanManageProducts => AppSession.IsAdmin;

    public ICommand AddCommand { get; }
    public ICommand EditCommand { get; }
    public ICommand PrintLabelCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand SearchCommand { get; }

    private async Task LoadProductsAsync()
    {
        var products = await ServiceLocator.RunAsync(async uow =>
            (await ServiceLocator.CreateProductService(uow).GetAllProductsAsync()).ToList());
        Populate(products);
    }

    private async Task SearchProductsAsync()
    {
        var term = SearchText.Trim();
        var products = await ServiceLocator.RunAsync(async uow =>
        {
            var service = ServiceLocator.CreateProductService(uow);
            return (await (string.IsNullOrWhiteSpace(term)
                ? service.GetAllProductsAsync()
                : service.SearchProductsAsync(term))).ToList();
        });

        Populate(products);
    }

    private async Task ReloadAsync()
    {
        if (string.IsNullOrWhiteSpace(SearchText))
        {
            await LoadProductsAsync();
        }
        else
        {
            await SearchProductsAsync();
        }
    }

    private void Populate(IEnumerable<Product> products)
    {
        var selectedId = SelectedProduct?.Id;

        Products.Clear();
        foreach (var product in products)
        {
            Products.Add(new ProductListItem
            {
                Id = product.Id,
                Name = product.Name,
                CategoryName = product.Category?.Name ?? "-",
                Barcode = product.Barcode,
                ProductCode = product.ProductCode,
                PluCode = product.PLUCode ?? string.Empty,
                Unit = product.Unit == ProductUnit.Kilogram ? "kg" : "adet",
                SalesPrice = product.SalesPrice,
                PurchasePrice = product.PurchasePrice,
                VatRate = product.VatRate,
                StockQuantity = product.StockQuantity,
                MinStockLevel = product.MinStockLevel,
                IsLowStock = product.IsLowStock,
                IsActive = product.IsActive
            });
        }

        SelectedProduct = Products.FirstOrDefault(p => p.Id == selectedId);
        OnPropertyChanged(nameof(HasProducts));
    }

    private async Task AddProductAsync()
    {
        if (!CanManageProducts)
        {
            NotificationService.Show("Ürün ekleme için yönetici yetkisi gerekir.", "Yetki Yetersiz",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var categories = await ServiceLocator.RunAsync(async uow =>
                (await ServiceLocator.CreateCategoryService(uow).GetAllCategoriesAsync()).ToList());

            if (categories.Count == 0)
            {
                NotificationService.Show("Önce bir ürün kategorisi oluşturulmalıdır.", "Kategori Yok",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var dialog = new ProductEditWindow(categories)
            {
                Owner = Application.Current.MainWindow
            };

            if (dialog.ShowDialog() != true || dialog.Result == null)
            {
                return;
            }

            await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateProductService(uow).CreateProductAsync(dialog.Result));

            NotificationService.Show("Ürün başarıyla eklendi.", "İşlem Başarılı",
                MessageBoxButton.OK, MessageBoxImage.Information);
            await ReloadAsync();
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Ürün eklenemedi:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task EditProductAsync(object? parameter)
    {
        if (!CanManageProducts)
        {
            NotificationService.Show("Ürün ve fiyat düzenleme için yönetici yetkisi gerekir.", "Yetki Yetersiz",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var id = ResolveProductId(parameter);
        if (!id.HasValue)
        {
            NotificationService.Show("Düzenlemek için bir ürün seçin.", "Uyarı",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var (product, categories) = await ServiceLocator.RunAsync(async uow =>
            {
                var productService = ServiceLocator.CreateProductService(uow);
                return (await productService.GetProductByIdAsync(id.Value),
                    (await ServiceLocator.CreateCategoryService(uow).GetAllCategoriesAsync()).ToList());
            });

            if (product == null)
            {
                NotificationService.Show("Ürün bulunamadı. Listeyi yenileyin.", "Hata",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var dialog = new ProductEditWindow(categories, product)
            {
                Owner = Application.Current.MainWindow
            };

            if (dialog.ShowDialog() != true || dialog.Result == null)
            {
                return;
            }

            await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateProductService(uow).UpdateProductAsync(dialog.Result));

            NotificationService.Show("Ürün güncellendi.", "İşlem Başarılı",
                MessageBoxButton.OK, MessageBoxImage.Information);
            await ReloadAsync();
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Ürün güncellenemedi:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task PrintLabelAsync(object? parameter)
    {
        var id = ResolveProductId(parameter);
        if (!id.HasValue)
        {
            NotificationService.Show("Etiket yazdırmak için bir ürün seçin.", "Uyarı",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var (product, settings, lots) = await ServiceLocator.RunAsync(async uow =>
            {
                var productService = ServiceLocator.CreateProductService(uow);
                var settingsService = ServiceLocator.CreateSettingsService(uow);
                return (await productService.GetProductByIdAsync(id.Value),
                    await settingsService.GetAllAsync(), await uow.StockLots.ListReadOnlyAsync(l => l.ProductId == id.Value));
            });

            if (product == null)
            {
                NotificationService.Show("Ürün bulunamadı. Listeyi yenileyin.", "Hata",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (string.IsNullOrWhiteSpace(product.Barcode))
            {
                NotificationService.Show(
                    "Etiket için ürünün EAN-13 barkodu olmalıdır. Ürünü düzenleyip barkod üretin.",
                    "Barkod Yok",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            var dialog = new LabelPrintWindow(product, settings, lots)
            {
                Owner = Application.Current.MainWindow
            };
            dialog.ShowDialog();
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Etiket penceresi açılamadı:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task DeleteProductAsync(object? parameter)
    {
        if (!CanManageProducts)
        {
            NotificationService.Show("Ürün silme için yönetici yetkisi gerekir.", "Yetki Yetersiz",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var item = parameter as ProductListItem ?? SelectedProduct;
        if (item == null)
        {
            NotificationService.Show("Silmek için bir ürün seçin.", "Uyarı",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!NotificationService.Confirm(
                "Ürünü Sil",
                $"'{item.Name}' ürününü silmek istediğinize emin misiniz?\n\nSatış geçmişi korunur; ürün yeni satışlarda görünmez.",
                "Ürünü Sil",
                "Vazgeç",
                ConfirmTone.Danger))
        {
            return;
        }

        try
        {
            await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateProductService(uow).DeleteProductAsync(item.Id));

            NotificationService.Show("Ürün silindi.", "İşlem Başarılı",
                MessageBoxButton.OK, MessageBoxImage.Information);
            await ReloadAsync();
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Ürün silinemedi:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private int? ResolveProductId(object? parameter)
    {
        return parameter switch
        {
            ProductListItem item => item.Id,
            int id => id,
            _ => SelectedProduct?.Id
        };
    }
}

public class ProductListItem
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public string Barcode { get; set; } = string.Empty;
    public string ProductCode { get; set; } = string.Empty;
    public string PluCode { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public decimal PurchasePrice { get; set; }
    public decimal SalesPrice { get; set; }
    public decimal VatRate { get; set; }
    public decimal StockQuantity { get; set; }
    public decimal MinStockLevel { get; set; }
    public bool IsLowStock { get; set; }
    public bool IsActive { get; set; }
}
