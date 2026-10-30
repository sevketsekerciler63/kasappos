using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using KasapPOS.Core;
using KasapPOS.Services;
using KasapPOS.WPF.Helpers;
using KasapPOS.WPF.Services;

namespace KasapPOS.WPF.ViewModels;

public class SaleViewModel : ViewModelBase
{
    private readonly List<SaleProductItem> _allProducts = new();
    private int? _lastSaleId;
    private bool _isCompletingSale;
    private readonly SaleCheckoutOperations _checkout;
    private FormDraftSession? _draft;
    private string _requestId = string.Empty;
    public Task Initialization { get; }
    public bool CanEditSale => !_isCompletingSale && CanUseDraft;

    public SaleViewModel() : this(new SaleCheckoutOperations()) { }

    public SaleViewModel(SaleCheckoutOperations checkout, FormDraftStore? draftStore = null)
    {
        _checkout = checkout;
        AddByBarcodeCommand = new RelayCommand(async _ => await AddByBarcodeAsync());
        AddSelectedProductCommand = new RelayCommand(async _ => await AddSelectedProductAsync());
        RemoveItemCommand = new RelayCommand(_ => RemoveSelectedItem());
        IncreaseQuantityCommand = new RelayCommand(_ => ChangeSelectedQuantity(1));
        DecreaseQuantityCommand = new RelayCommand(_ => ChangeSelectedQuantity(-1));
        UpdateQuantityCommand = new RelayCommand(_ => UpdateSelectedQuantity());
        CompleteSaleCommand = new RelayCommand(async _ => await CompleteSaleAsync(), _ => CanEditSale);
        CancelSaleCommand = new RelayCommand(_ => CancelSale());
        RefreshProductsCommand = new RelayCommand(async _ => await LoadProductsAsync());
        PrintLastReceiptCommand = new RelayCommand(async _ => await PrintLastReceiptAsync());
        FillMixedCardCommand = new RelayCommand(_ => FillMixedCard());
        NewSale();
        _draft = new FormDraftSession(this, DraftForms.Spec("sale"), () => _requestId, value => _requestId = value,
            () => _isCompletingSale, draftStore, recovered => { _lastSaleId = recovered.ResultId; ScanStatusText = $"Önceki fiş kayıtlı: {recovered.Reference}."; });
        Initialization = InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        await LoadProductsAsync();
        await LoadCustomersAsync();
        await LoadDiscountLimitAsync();
        await LoadCashRegisterStatusAsync();
        _draft?.Start();
    }

    public ObservableCollection<SaleProductItem> Products { get; } = new();
    public ObservableCollection<CartItem> Cart { get; } = new();
    public ObservableCollection<CustomerOption> Customers { get; } = new();

    private string _barcodeInput = string.Empty;
    public string BarcodeInput
    {
        get => _barcodeInput;
        set => SetProperty(ref _barcodeInput, value);
    }

    private string _searchText = string.Empty;
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                ApplyProductFilter();
            }
        }
    }

    private string _quantityText = "1";
    public string QuantityText
    {
        get => _quantityText;
        set => SetProperty(ref _quantityText, value);
    }

    public decimal QuantityInput => Math.Max(0.001m, InputParser.ParseDecimal(QuantityText));

    private SaleProductItem? _selectedProduct;
    public SaleProductItem? SelectedProduct
    {
        get => _selectedProduct;
        set => SetProperty(ref _selectedProduct, value);
    }

    private CartItem? _selectedCartItem;
    public CartItem? SelectedCartItem
    {
        get => _selectedCartItem;
        set
        {
            if (SetProperty(ref _selectedCartItem, value))
            {
                CartQuantityText = value == null
                    ? string.Empty
                    : InputParser.ToInputText(value.Quantity);
            }
        }
    }

    private string _cartQuantityText = string.Empty;
    public string CartQuantityText
    {
        get => _cartQuantityText;
        set => SetProperty(ref _cartQuantityText, value);
    }

    private string _discountText = string.Empty;
    public string DiscountText
    {
        get => _discountText;
        set
        {
            if (SetProperty(ref _discountText, value))
            {
                RecalculateTotals();
            }
        }
    }

    private string _cashReceivedText = string.Empty;
    public string CashReceivedText
    {
        get => _cashReceivedText;
        set
        {
            if (SetProperty(ref _cashReceivedText, value))
            {
                OnPropertyChanged(nameof(CashReceived));
                OnPropertyChanged(nameof(ChangeAmount));
                OnPropertyChanged(nameof(ChangeCaption));
                OnPropertyChanged(nameof(ChangeDisplay));
                OnPropertyChanged(nameof(IsCashSufficient));
            }
        }
    }

    private string _mixedCashText = string.Empty;
    public string MixedCashText
    {
        get => _mixedCashText;
        set
        {
            if (SetProperty(ref _mixedCashText, value))
            {
                RaiseMixedPayment();
            }
        }
    }

    private string _mixedCardText = string.Empty;
    public string MixedCardText
    {
        get => _mixedCardText;
        set
        {
            if (SetProperty(ref _mixedCardText, value))
            {
                RaiseMixedPayment();
            }
        }
    }

    private string _mixedCashReceivedText = string.Empty;
    public string MixedCashReceivedText
    {
        get => _mixedCashReceivedText;
        set
        {
            if (SetProperty(ref _mixedCashReceivedText, value))
            {
                RaiseMixedPayment();
            }
        }
    }

    private PaymentMethod _selectedPaymentMethod = PaymentMethod.Nakit;
    public PaymentMethod SelectedPaymentMethod
    {
        get => _selectedPaymentMethod;
        set
        {
            if (SetProperty(ref _selectedPaymentMethod, value))
            {
                OnPropertyChanged(nameof(IsCashPayment));
                OnPropertyChanged(nameof(IsCardPayment));
                OnPropertyChanged(nameof(IsCreditSale));
                OnPropertyChanged(nameof(IsMixedPayment));
                OnPropertyChanged(nameof(SelectedCustomerDebtText));
                OnPropertyChanged(nameof(ChangeAmount));
                OnPropertyChanged(nameof(ChangeCaption));
                OnPropertyChanged(nameof(ChangeDisplay));
                OnPropertyChanged(nameof(IsCashSufficient));
                RaiseMixedPayment();
            }
        }
    }

    private CustomerOption? _selectedCustomer;
    public CustomerOption? SelectedCustomer
    {
        get => _selectedCustomer;
        set
        {
            if (SetProperty(ref _selectedCustomer, value))
            {
                OnPropertyChanged(nameof(SelectedCustomerDebtText));
            }
        }
    }

    private string _scanStatusText = string.Empty;
    public string ScanStatusText
    {
        get => _scanStatusText;
        set { if (SetProperty(ref _scanStatusText, value)) OnPropertyChanged(nameof(HasScanError)); }
    }
    public bool HasScanError => ScanStatusText.StartsWith("Sepete eklenmedi:", StringComparison.Ordinal) ||
        ScanStatusText.StartsWith("Satış kaydedilmedi", StringComparison.Ordinal) ||
        ScanStatusText.StartsWith("Satışın sonucu", StringComparison.Ordinal) ||
        ScanStatusText.StartsWith("Satış tamamlanamadı", StringComparison.Ordinal);

    public decimal SubTotal => Cart.Sum(i => i.TotalPrice);

    public decimal DiscountAmount => Math.Max(0, Math.Min(InputParser.ParseDecimal(DiscountText), SubTotal));

    public decimal TotalAmount => Math.Max(0, SubTotal - DiscountAmount);

    public bool IsCashier => AppSession.IsAuthenticated && !AppSession.IsAdmin;

    private bool _isCashRegisterOpen = true;
    public bool IsCashRegisterOpen
    {
        get => _isCashRegisterOpen;
        private set
        {
            if (SetProperty(ref _isCashRegisterOpen, value))
            {
                OnPropertyChanged(nameof(IsCashRegisterClosed));
            }
        }
    }

    public bool IsCashRegisterClosed => !IsCashRegisterOpen;

    public void RefreshCashRegisterStatus()
    {
        _ = LoadCashRegisterStatusAsync();
    }

    private async Task LoadCashRegisterStatusAsync()
    {
        try
        {
            var open = await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateCashRegisterService(uow).GetOpenSessionAsync());
            IsCashRegisterOpen = open != null;
        }
        catch
        {
            // Kasa durumu okunamazsa satış akışını kilitlemek yerine mevcut
            // durumu koru; tamamlamada tekrar ve kesin kontrol yapılır.
        }
    }

    private decimal _cashierDiscountLimitPercent = 10m;
    public decimal CashierDiscountLimitPercent
    {
        get => _cashierDiscountLimitPercent;
        private set
        {
            if (SetProperty(ref _cashierDiscountLimitPercent, value))
            {
                OnPropertyChanged(nameof(DiscountLimitText));
            }
        }
    }

    public string DiscountLimitText
    {
        get
        {
            if (!IsCashier)
            {
                return string.Empty;
            }

            var maxAmount = Math.Round(SubTotal * CashierDiscountLimitPercent / 100m, 2);
            return $"Kasiyer indirimi en fazla %{CashierDiscountLimitPercent:N0} ({maxAmount:N2} ₺)";
        }
    }

    private async Task LoadDiscountLimitAsync()
    {
        if (!IsCashier)
        {
            return;
        }

        var limit = await ServiceLocator.RunAsync(async uow =>
            await ServiceLocator.CreateSettingsService(uow)
                .GetDecimalAsync("CashierDiscountLimitPercent", 10m));
        CashierDiscountLimitPercent = limit < 0 ? 0 : limit;
        OnPropertyChanged(nameof(DiscountLimitText));
    }

    public decimal TaxAmount
    {
        get
        {
            var subtotal = SubTotal;
            if (subtotal <= 0)
            {
                return 0;
            }

            var ratio = TotalAmount / subtotal;
            return Math.Round(Cart.Sum(i =>
            {
                var line = i.TotalPrice * ratio;
                return i.VatRate > 0 ? line * i.VatRate / (100m + i.VatRate) : 0m;
            }), 2);
        }
    }

    public string TaxAmountText => $"KDV (dahil): {TaxAmount:N2} ₺";

    public decimal CashReceived => InputParser.ParseDecimal(CashReceivedText);

    public decimal ChangeAmount => IsCashPayment ? CashReceived - TotalAmount : 0m;

    public string ChangeCaption => ChangeAmount < 0 ? "Eksik Tutar" : "Para Üstü";

    public string ChangeDisplay => $"{Math.Abs(ChangeAmount):N2} ₺";

    public bool IsCashSufficient => !IsCashPayment || CashReceived >= TotalAmount;

    public bool IsCashPayment => SelectedPaymentMethod == PaymentMethod.Nakit;

    public bool IsCardPayment => SelectedPaymentMethod == PaymentMethod.Kart;

    public bool IsCreditSale => SelectedPaymentMethod == PaymentMethod.Veresiye;

    public bool IsMixedPayment => SelectedPaymentMethod == PaymentMethod.Karma;

    public decimal MixedCash => InputParser.ParseDecimal(MixedCashText);

    public decimal MixedCard => InputParser.ParseDecimal(MixedCardText);

    public decimal MixedCashReceived =>
        string.IsNullOrWhiteSpace(MixedCashReceivedText) ? MixedCash : InputParser.ParseDecimal(MixedCashReceivedText);

    public decimal MixedAppliedTotal => Math.Round(MixedCash + MixedCard, 2);

    public decimal MixedDifference => Math.Round(TotalAmount - MixedAppliedTotal, 2);

    public decimal MixedChange => Math.Max(0m, Math.Round(MixedCashReceived - MixedCash, 2));

    public bool IsMixedSufficient =>
        MixedCash > 0 && MixedCard > 0 &&
        MixedDifference == 0m &&
        MixedCashReceived >= MixedCash;

    public string MixedDifferenceText => MixedDifference switch
    {
        > 0m => $"Eksik: {MixedDifference:N2} ₺",
        < 0m => $"Fazla: {Math.Abs(MixedDifference):N2} ₺",
        _ => "Tutar tamam."
    };

    public string MixedChangeCaption => IsMixedSufficient ? "Para Üstü" : "Kontrol Edin";

    public string MixedChangeDisplay => $"{MixedChange:N2} ₺";

    public bool HasItems => Cart.Count > 0;

    public bool HasCustomers => Customers.Count > 0;

    public int ItemCount => Cart.Count;

    public string SelectedCustomerDebtText
    {
        get
        {
            if (SelectedCustomer == null)
            {
                return string.Empty;
            }

            return SelectedCustomer.TotalDebt > 0
                ? $"Mevcut borç: {SelectedCustomer.TotalDebt:N2} ₺"
                : SelectedCustomer.TotalDebt < 0
                    ? $"Müşteri alacağı: {Math.Abs(SelectedCustomer.TotalDebt):N2} ₺"
                    : "Müşterinin borcu yok.";
        }
    }

    public ICommand AddByBarcodeCommand { get; }
    public ICommand AddSelectedProductCommand { get; }
    public ICommand RemoveItemCommand { get; }
    public ICommand IncreaseQuantityCommand { get; }
    public ICommand DecreaseQuantityCommand { get; }
    public ICommand UpdateQuantityCommand { get; }
    public ICommand CompleteSaleCommand { get; }
    public ICommand CancelSaleCommand { get; }
    public ICommand RefreshProductsCommand { get; }
    public ICommand PrintLastReceiptCommand { get; }
    public ICommand FillMixedCardCommand { get; }

    public void NewSale()
    {
        using var draftPause = _draft?.Pause();
        if (_draft != null && !_draft.TryReset()) return;
        _requestId = Guid.NewGuid().ToString("N");
        foreach (var item in Cart)
        {
            item.PropertyChanged -= CartItem_PropertyChanged;
        }

        Cart.Clear();
        SelectedCartItem = null;
        CartQuantityText = string.Empty;
        BarcodeInput = string.Empty;
        SearchText = string.Empty;
        QuantityText = "1";
        DiscountText = string.Empty;
        CashReceivedText = string.Empty;
        MixedCashText = string.Empty;
        MixedCardText = string.Empty;
        MixedCashReceivedText = string.Empty;
        SelectedPaymentMethod = PaymentMethod.Nakit;
        SelectedCustomer = null;
        ScanStatusText = string.Empty;
        RecalculateTotals();
    }

    private async Task LoadProductsAsync()
    {
        using var draftPause = _draft?.Pause();
        var (products, sellable) = await ServiceLocator.RunAsync(async uow =>
            ((await ServiceLocator.CreateProductService(uow).GetAllProductsAsync()).ToList(),
             await new KasapPOS.Services.StockLotService(uow).GetAvailabilityAsync()));

        _allProducts.Clear();
        _allProducts.AddRange(products
            .Where(p => p.IsActive)
            .OrderBy(p => p.Name)
            .Select(p => new SaleProductItem
            {
                Id = p.Id,
                Name = p.Name,
                Barcode = p.Barcode,
                PluCode = p.PLUCode ?? string.Empty,
                CategoryName = p.Category?.Name ?? "-",
                SalesPrice = p.SalesPrice,
                VatRate = p.VatRate,
                StockQuantity = Math.Min(p.StockQuantity, sellable.GetValueOrDefault(p.Id)?.Quantity ?? 0m),
                HasUnknownExpiry = (sellable.GetValueOrDefault(p.Id)?.UnknownExpiryQuantity ?? 0m) > 0,
                PhysicalStockQuantity = p.StockQuantity,
                UnitType = p.Unit
            }));

        ApplyProductFilter();
    }

    private async Task LoadCustomersAsync()
    {
        using var draftPause = _draft?.Pause();
        var selectedId = SelectedCustomer?.Id;
        var customers = await ServiceLocator.RunAsync(async uow =>
            (await ServiceLocator.CreateCustomerService(uow).GetAllCustomersAsync()).ToList());

        Customers.Clear();
        foreach (var customer in customers.Where(c => c.IsActive).OrderBy(c => c.Name))
        {
            Customers.Add(new CustomerOption
            {
                Id = customer.Id,
                Name = customer.Name,
                TotalDebt = customer.TotalDebt
            });
        }

        SelectedCustomer = Customers.FirstOrDefault(c => c.Id == selectedId);
        OnPropertyChanged(nameof(HasCustomers));
    }

    private void ApplyProductFilter()
    {
        var term = SearchText?.Trim() ?? string.Empty;

        Products.Clear();
        foreach (var product in _allProducts.Where(p =>
                     string.IsNullOrWhiteSpace(term) ||
                     p.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                     p.Barcode.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                     p.PluCode.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                     p.CategoryName.Contains(term, StringComparison.OrdinalIgnoreCase)).Take(250))
        {
            Products.Add(product);
        }
    }

    private async Task AddByBarcodeAsync()
    {
        var barcode = BarcodeInput.Trim();
        if (string.IsNullOrWhiteSpace(barcode))
        {
            return;
        }

        var quantity = QuantityInput;
        decimal? unitPriceOverride = null;
        var scaleInfo = string.Empty;

        var product = await ServiceLocator.RunAsync(async uow =>
            await ServiceLocator.CreateProductService(uow).GetProductByBarcodeAsync(barcode));

        if (product == null)
        {
            ScaleProductMatch? scaleResult;
            try
            {
                scaleResult = await ServiceLocator.RunAsync(async uow =>
            {
                var settings = ServiceLocator.CreateSettingsService(uow);
                var prefix = await settings.GetAsync("ScaleBarcodePrefix") ?? "2";
                var format = await settings.GetAsync("ScaleBarcodeFormat") ?? "{PLU:6}{WEIGHT:5}";
                var weightUnit = await settings.GetAsync("ScaleWeightUnit") ?? "g";
                var autoDetect = await settings.GetBoolAsync("ScaleAutoDetect", true);
                var barcodeService = new BarcodeService(prefix, format, weightUnit, autoDetect);
                var candidates = barcodeService.ParseVariableWeightBarcodes(barcode);
                if (candidates.Count == 0)
                {
                    return null;
                }

                var productService = ServiceLocator.CreateProductService(uow);
                return await ScaleBarcodeLookup.FindAsync(productService, candidates);
            });
            }
            catch (FormatException ex)
            {
                BarcodeInput = string.Empty;
                ScanStatusText = $"Sepete eklenmedi: {ex.Message}";
                return;
            }

            if (scaleResult != null)
            {
                product = scaleResult.Product;
                var parsed = scaleResult.Barcode;
                var resolution = ScaleSaleCalculator.Resolve(
                    parsed.Weight, parsed.Price, product.SalesPrice, quantity);

                if (resolution.Error != null)
                {
                    BarcodeInput = string.Empty;
                    ScanStatusText = $"Sepete eklenmedi: {resolution.Error}";
                    return;
                }

                quantity = resolution.Quantity;
                unitPriceOverride = resolution.UnitPrice;

                if (parsed.Weight is > 0 && parsed.Price is > 0)
                {
                    scaleInfo = $"Terazi barkodu okundu: {quantity:N3} kg / {parsed.Price.Value:N2} ₺";
                }
                else if (parsed.Weight is > 0)
                {
                    scaleInfo = $"Terazi barkodu okundu: {quantity:N3} kg";
                }
                else if (parsed.Price is > 0)
                {
                    scaleInfo = $"Terazi barkodu okundu: {parsed.Price.Value:N2} ₺ / {quantity:N3} kg";
                }
                else
                {
                    scaleInfo = $"Terazi barkodu okundu: {parsed.ProductCode}";
                }
            }
        }

        if (product == null)
        {
            NotificationService.Show(
                $"Barkod veya ürün kodu bulunamadı: {barcode}\n\nÜrünler ekranından ürün ekleyebilirsiniz.",
                "Ürün Bulunamadı",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Warning);
            BarcodeInput = string.Empty;
            ScanStatusText = string.Empty;
            return;
        }

        if (AddProductToCart(product, quantity, unitPriceOverride))
        {
            ScanStatusText = string.IsNullOrEmpty(scaleInfo)
                ? $"{product.Name} sepete eklendi."
                : scaleInfo;
        }

        BarcodeInput = string.Empty;
    }

    private async Task AddSelectedProductAsync()
    {
        if (SelectedProduct == null)
        {
            NotificationService.Show("Önce listeden bir ürün seçin.", "Uyarı");
            return;
        }

        var product = await ServiceLocator.RunAsync(async uow =>
            await ServiceLocator.CreateProductService(uow).GetProductByIdAsync(SelectedProduct.Id));

        if (product == null)
        {
            NotificationService.Error("Seçilen ürün bulunamadı. Listeyi yenileyin.", "Ürün Bulunamadı");
            return;
        }

        if (AddProductToCart(product, QuantityInput, null))
        {
            ScanStatusText = $"{product.Name} sepete eklendi.";
        }
    }

    private bool AddProductToCart(Product product, decimal quantity, decimal? unitPriceOverride)
    {
        var sellableStock = Math.Min(product.StockQuantity, _allProducts.FirstOrDefault(p => p.Id == product.Id)?.StockQuantity ?? 0m);
        var requestedQuantity = quantity <= 0 ? 1m : quantity;
        if (product.Unit == ProductUnit.Adet && requestedQuantity != decimal.Truncate(requestedQuantity))
        {
            NotificationService.Show("Adet birimli ürünlerde miktar tam sayı olmalıdır.", "Geçersiz Miktar");
            return false;
        }

        if (sellableStock <= 0)
        {
            NotificationService.Show($"'{product.Name}' ürünü için satılabilir stok yok. STT ve parti kontrol durumunu inceleyin.", "Stok Yok",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
            return false;
        }

        var price = unitPriceOverride ?? product.SalesPrice;
        // Labels can carry different prices for the same product. Keep those
        // lines separate while checking stock across all of them.
        var existing = Cart.FirstOrDefault(c => c.ProductId == product.Id && c.UnitPrice == price);
        var newQuantity = Cart.Where(c => c.ProductId == product.Id).Sum(c => c.Quantity) + requestedQuantity;

        if (newQuantity > sellableStock)
        {
            NotificationService.Show(
                $"Yetersiz stok: {product.Name}\nStok: {sellableStock:N3}\nSepetteki toplam: {newQuantity:N3}",
                "Yetersiz Stok",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Warning);
            return false;
        }

        if (existing != null)
        {
            existing.StockQuantity = sellableStock;
            existing.Quantity += requestedQuantity;
            SelectedCartItem = existing;
        }
        else
        {
            var item = new CartItem
            {
                ProductId = product.Id,
                ProductName = product.Name,
                UnitPrice = price,
                UnitType = product.Unit,
                VatRate = product.VatRate,
                StockQuantity = sellableStock,
                Quantity = requestedQuantity
            };
            item.PropertyChanged += CartItem_PropertyChanged;
            Cart.Add(item);
            SelectedCartItem = item;
        }

        RecalculateTotals();
        return true;
    }

    private void RemoveSelectedItem()
    {
        if (SelectedCartItem == null)
        {
            return;
        }

        SelectedCartItem.PropertyChanged -= CartItem_PropertyChanged;
        Cart.Remove(SelectedCartItem);
        SelectedCartItem = Cart.LastOrDefault();
        RecalculateTotals();
    }

    private void ChangeSelectedQuantity(int direction)
    {
        if (SelectedCartItem == null)
        {
            return;
        }

        var step = SelectedCartItem.UnitType == ProductUnit.Kilogram ? 0.5m : 1m;
        var newQuantity = SelectedCartItem.Quantity + (direction * step);

        if (newQuantity <= 0)
        {
            RemoveSelectedItem();
            return;
        }

        if (newQuantity + Cart.Where(c => c.ProductId == SelectedCartItem.ProductId && c != SelectedCartItem)
                .Sum(c => c.Quantity) > SelectedCartItem.StockQuantity)
        {
            NotificationService.Show(
                $"Yetersiz stok. Bu ürün için en fazla {SelectedCartItem.StockQuantity:N3} {SelectedCartItem.Unit} satabilirsiniz.",
                "Yetersiz Stok",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Warning);
            return;
        }

        SelectedCartItem.Quantity = newQuantity;
        CartQuantityText = InputParser.ToInputText(newQuantity);
    }

    private void UpdateSelectedQuantity()
    {
        if (SelectedCartItem == null)
        {
            NotificationService.Show("Önce sepetten bir ürün seçin.", "Uyarı");
            return;
        }

        var quantity = InputParser.ParseDecimal(CartQuantityText);
        if (SelectedCartItem.UnitType == ProductUnit.Adet && quantity != decimal.Truncate(quantity))
        {
            NotificationService.Show("Adet birimli ürünlerde miktar tam sayı olmalıdır.", "Geçersiz Miktar");
            return;
        }
        if (quantity <= 0)
        {
            RemoveSelectedItem();
            return;
        }

        if (quantity + Cart.Where(c => c.ProductId == SelectedCartItem.ProductId && c != SelectedCartItem)
                .Sum(c => c.Quantity) > SelectedCartItem.StockQuantity)
        {
            NotificationService.Show(
                $"Yetersiz stok. Bu ürün için en fazla {SelectedCartItem.StockQuantity:N3} {SelectedCartItem.Unit} satabilirsiniz.",
                "Yetersiz Stok",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Warning);
            return;
        }

        SelectedCartItem.Quantity = quantity;
        CartQuantityText = InputParser.ToInputText(quantity);
    }

    private void CartItem_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(CartItem.Quantity) && e.PropertyName != nameof(CartItem.TotalPrice))
        {
            return;
        }

        if (ReferenceEquals(sender, SelectedCartItem) && sender is CartItem item)
        {
            CartQuantityText = InputParser.ToInputText(item.Quantity);
        }

        RecalculateTotals();
    }

    private async Task CompleteSaleAsync()
    {
        if (_isCompletingSale) return;
        _isCompletingSale = true;
        OnPropertyChanged(nameof(CanEditSale));
        CommandManager.InvalidateRequerySuggested();
        try
        {
            await Initialization;
            await CompleteSaleCoreAsync();
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Satış tamamlanamadı:\n{ex.Message}", "Satış Hatası",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
        }
        finally
        {
            _isCompletingSale = false;
            OnPropertyChanged(nameof(CanEditSale));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private async Task CompleteSaleCoreAsync()
    {
        if (!Cart.Any())
        {
            NotificationService.Show("Sepet boş. Önce ürün ekleyin.", "Uyarı");
            return;
        }

        if (TotalAmount <= 0)
        {
            NotificationService.Show("Satış toplamı sıfırdan büyük olmalıdır.", "Uyarı");
            return;
        }

        if (AppSession.IsAuthenticated)
        {
            var openSession = await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateCashRegisterService(uow).GetOpenSessionAsync());
            IsCashRegisterOpen = openSession != null;
            if (openSession == null)
            {
                NotificationService.Show(
                    "Kasa açık değil. Satış tamamlamak için önce Kasa ekranından açılış yapın.",
                    "Kasa Kapalı",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Warning);
                return;
            }
        }

        if (IsCreditSale && SelectedCustomer == null)
        {
            NotificationService.Show("Veresiye satış için müşteri seçmelisiniz.", "Müşteri Seçilmedi",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
            return;
        }

        if (IsCashPayment && CashReceived < TotalAmount)
        {
            NotificationService.Show(
                $"Alınan para toplam tutardan az.\nToplam: {TotalAmount:N2} ₺\nAlınan: {CashReceived:N2} ₺",
                "Eksik Ödeme",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Warning);
            return;
        }

        if (IsMixedPayment)
        {
            if (MixedCash <= 0 || MixedCard <= 0)
            {
                NotificationService.Show(
                    "Karma ödemede hem nakit hem kart tutarı sıfırdan büyük olmalıdır.",
                    "Eksik Ödeme",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Warning);
                return;
            }

            if (MixedDifference != 0m)
            {
                NotificationService.Show(
                    $"Nakit ve kart toplamı satış tutarına eşit olmalıdır.\n" +
                    $"Toplam: {TotalAmount:N2} ₺\n" +
                    $"Nakit + Kart: {MixedAppliedTotal:N2} ₺\n" +
                    $"Fark: {MixedDifference:N2} ₺",
                    "Karma Ödeme Tutmuyor",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Warning);
                return;
            }

            if (MixedCashReceived < MixedCash)
            {
                NotificationService.Show(
                    $"Alınan nakit, nakit tutarından az.\n" +
                    $"Nakit tutar: {MixedCash:N2} ₺\n" +
                    $"Alınan nakit: {MixedCashReceived:N2} ₺",
                    "Eksik Nakit",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Warning);
                return;
            }
        }

        if (IsCashier && DiscountAmount > 0)
        {
            var maxDiscount = Math.Round(SubTotal * CashierDiscountLimitPercent / 100m, 2);
            if (DiscountAmount > maxDiscount)
            {
                NotificationService.Show(
                    $"Kasiyer indirimi en fazla %{CashierDiscountLimitPercent:N0} olabilir.\n" +
                    $"Bu satışta en fazla {maxDiscount:N2} ₺ indirim yapabilirsiniz.\n\n" +
                    "Daha yüksek indirim için yönetici hesabıyla giriş yapın.",
                    "İndirim Limiti",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Warning);
                return;
            }
        }

        var paidAmount = SelectedPaymentMethod switch
        {
            PaymentMethod.Nakit => CashReceived,
            PaymentMethod.Kart => TotalAmount,
            PaymentMethod.Veresiye => 0m,
            PaymentMethod.Karma => Math.Round(TotalAmount + MixedChange, 2),
            _ => CashReceived
        };

        var sale = new Sale
        {
            ClientRequestId = _requestId,
            CustomerId = IsCreditSale ? SelectedCustomer!.Id : null,
            TotalAmount = TotalAmount,
            DiscountAmount = DiscountAmount,
            PaidAmount = paidAmount,
            ChangeAmount = IsCashPayment ? ChangeAmount : IsMixedPayment ? MixedChange : 0,
            PaymentMethod = SelectedPaymentMethod,
            Status = SaleStatus.Tamamlandi,
            Items = Cart.Select(c => new SaleItem
            {
                ProductId = c.ProductId,
                ProductNameSnapshot = c.ProductName,
                UnitPrice = c.UnitPrice,
                Quantity = c.Quantity,
                TotalPrice = c.TotalPrice,
                Unit = c.Unit,
                VatRate = c.VatRate
            }).ToList(),
            Payments = IsMixedPayment
                ? new List<Payment>
                {
                    new() { Method = PaymentMethod.Nakit, Amount = MixedCash },
                    new() { Method = PaymentMethod.Kart, Amount = MixedCard }
                }
                : new List<Payment>()
        };

        int? savedSaleId = null;
        string? savedSaleNumber = null;
        var requestId = _requestId;
        var sentToService = false;
        try
        {
            _draft?.BeforeSubmit("Sale");
            sentToService = true;
            var created = await _checkout.SaveAsync(sale);
            _draft?.Complete();
            savedSaleId = created.Id;
            savedSaleNumber = created.SaleNumber;
            _lastSaleId = created.Id;
            // The transaction is committed: a later refresh/print failure must
            // never leave the already-sold cart available for a second sale.
            NewSale();
            var autoPrint = await _checkout.ReadAutoPrintAsync();

            var changeText = created.ChangeAmount > 0
                ? $"\nPara üstü: {created.ChangeAmount:N2} ₺"
                : string.Empty;

            NotificationService.Success(
                $"Satış tamamlandı.\nFiş No: {created.SaleNumber}\nToplam: {created.TotalAmount:N2} ₺\nKDV (dahil): {created.TaxAmount:N2} ₺{changeText}",
                "Satış Tamamlandı",
                7);

            if (autoPrint)
            {
                try
                {
                    await PrintReceiptAsync(created.Id, false);
                }
                catch (Exception printEx)
                {
                    NotificationService.Show(
                        $"Satış kaydedildi ancak fiş yazdırılamadı:\n{printEx.Message}",
                        "Fiş Yazdırma Hatası",
                        System.Windows.MessageBoxButton.OK,
                        System.Windows.MessageBoxImage.Warning);
                }
            }

            await LoadProductsAsync();
            await LoadCustomersAsync();
            ScanStatusText = "Satış tamamlandı. Yeni satış için ürün okutabilirsiniz.";
        }
        catch (Exception ex)
        {
            _draft?.RejectConflict(ex);
            if (!sentToService)
            {
                ScanStatusText = ex is DraftConflictException
                    ? "Satış kaydedilmedi: Önceki fiş kayıtlı veya taslak başka pencerede değişti. Değiştirilen sepet korundu; geçmişi kontrol edin."
                    : "Satış kaydedilmedi: Taslak korunamadı. " + ex.Message;
                NotificationService.Error(ScanStatusText, "Taslak Kontrolü"); return;
            }
            if (ex is SaleRequestConflictException conflict)
            {
                _lastSaleId = conflict.ExistingSaleId;
                ScanStatusText = $"Satış kaydedilmedi: önceki fiş {conflict.ExistingSaleNumber} kayıtlı. Değiştirilen sepet korundu; satış geçmişini kontrol edin.";
                NotificationService.Error(ScanStatusText, "İşlem Çakışması");
                return;
            }
            var uncertain = false;
            if (!savedSaleId.HasValue)
            {
                try
                {
                    var recovered = await _checkout.FindAsync(requestId);
                    if (recovered != null && SaleRequest.Fingerprint(sale) != recovered.RequestFingerprint && SaleRequest.Fingerprint(sale) != SaleRequest.Fingerprint(recovered))
                    {
                        _draft?.RejectConflict(new SaleRequestConflictException(recovered.Id, recovered.SaleNumber));
                        ScanStatusText = "Önceki fiş kayıtlı; değiştirilen sepet korundu.";
                        NotificationService.Error(ScanStatusText, "İşlem Çakışması"); return;
                    }
                    savedSaleId = recovered?.Id;
                    savedSaleNumber = recovered?.SaleNumber;
                }
                catch { uncertain = true; }
            }
            if (savedSaleId.HasValue)
            {
                _lastSaleId = savedSaleId.Value;
                _draft?.Complete();
                NewSale();
            }
            var message = savedSaleId.HasValue
                ? $"Satış kaydedildi. Fiş: {savedSaleNumber}\nİşlem sonrası adım tamamlanamadı: {ex.Message}\nSatış geçmişinden kontrol edebilirsiniz."
                : uncertain ? $"Satışın sonucu doğrulanamadı. Sepet korundu. Satış geçmişini kontrol edin, ardından tekrar deneyin.\n{ex.Message}"
                : $"Satış tamamlanamadı:\n{ex.Message}";
            ScanStatusText = savedSaleId.HasValue ? $"Satış kaydedildi. Fiş: {savedSaleNumber}. Ayrıntılar satış geçmişinde." : message;
            NotificationService.Show(message, "Satış İşlemi",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
        }
    }

    private async Task PrintLastReceiptAsync()
    {
        if (!_lastSaleId.HasValue)
        {
            NotificationService.Info("Bu oturumda tamamlanmış bir satış bulunmuyor.", "Fiş Yazdır");
            return;
        }

        try
        {
            await PrintReceiptAsync(_lastSaleId.Value, true);
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Fiş yazdırılamadı:\n{ex.Message}", "Fiş Yazdırma Hatası",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
        }
    }

    private async Task PrintReceiptAsync(int saleId, bool showDialog)
    {
        await _checkout.PrintAsync(saleId, showDialog);
    }

    private void CancelSale()
    {
        if (Cart.Count == 0)
        {
            NewSale();
            return;
        }

        if (NotificationService.Confirm(
                "Sepeti temizle",
                "Sepetteki tüm ürünler kaldırılacak. Devam etmek istiyor musunuz?",
                "Sepeti Temizle",
                "Vazgeç",
                ConfirmTone.Danger))
        {
            NewSale();
        }
    }

    private void FillMixedCard()
    {
        var remaining = Math.Round(TotalAmount - MixedCash, 2);
        if (remaining <= 0)
        {
            NotificationService.Show(
                "Kart için kalan tutar yok. Nakit tutarı satış toplamından küçük olmalıdır.",
                "Kart Tutarı",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Warning);
            return;
        }

        MixedCardText = InputParser.ToInputText(remaining);
        ScanStatusText = $"Kart tutarı {remaining:N2} ₺ olarak dolduruldu.";
    }

    private void RaiseMixedPayment()
    {
        OnPropertyChanged(nameof(MixedCash));
        OnPropertyChanged(nameof(MixedCard));
        OnPropertyChanged(nameof(MixedCashReceived));
        OnPropertyChanged(nameof(MixedAppliedTotal));
        OnPropertyChanged(nameof(MixedDifference));
        OnPropertyChanged(nameof(MixedDifferenceText));
        OnPropertyChanged(nameof(MixedChange));
        OnPropertyChanged(nameof(MixedChangeCaption));
        OnPropertyChanged(nameof(MixedChangeDisplay));
        OnPropertyChanged(nameof(IsMixedSufficient));
    }

    private void RecalculateTotals()
    {
        OnPropertyChanged(nameof(SubTotal));
        OnPropertyChanged(nameof(DiscountAmount));
        OnPropertyChanged(nameof(TotalAmount));
        OnPropertyChanged(nameof(TaxAmount));
        OnPropertyChanged(nameof(TaxAmountText));
        OnPropertyChanged(nameof(ChangeAmount));
        OnPropertyChanged(nameof(ChangeCaption));
        OnPropertyChanged(nameof(ChangeDisplay));
        OnPropertyChanged(nameof(IsCashSufficient));
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(ItemCount));
        OnPropertyChanged(nameof(DiscountLimitText));
        RaiseMixedPayment();
    }

}

public class SaleProductItem
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Barcode { get; set; } = string.Empty;
    public string PluCode { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public decimal SalesPrice { get; set; }
    public decimal VatRate { get; set; }
    public decimal StockQuantity { get; set; }
    public ProductUnit UnitType { get; set; }

    public string Unit => UnitType == ProductUnit.Kilogram ? "kg" : "adet";
    public bool HasUnknownExpiry { get; set; }
    public decimal PhysicalStockQuantity { get; set; }
    public string StatusText => StockQuantity <= 0 ? (PhysicalStockQuantity > 0 ? "Satışa kapalı" : "Tükendi")
        : PhysicalStockQuantity > StockQuantity ? "STT / kontrol kısıtı" : HasUnknownExpiry ? "STT bilinmiyor" : "Stokta";
    public bool IsOutOfStock => StockQuantity <= 0;
}

public class CartItem : ViewModelBase
{
    private decimal _quantity = 1m;

    public int ProductId { get; init; }
    public string ProductName { get; init; } = string.Empty;
    public decimal UnitPrice { get; init; }
    public ProductUnit UnitType { get; init; }
    public decimal VatRate { get; init; }
    public decimal StockQuantity { get; set; }

    public string Unit => UnitType == ProductUnit.Kilogram ? "kg" : "adet";

    public decimal Quantity
    {
        get => _quantity;
        set
        {
            var normalized = value < 0 ? 0 : value;
            if (SetProperty(ref _quantity, normalized))
            {
                OnPropertyChanged(nameof(TotalPrice));
            }
        }
    }

    public decimal TotalPrice => Math.Round(Quantity * UnitPrice, 2);
}

public class CustomerOption
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal TotalDebt { get; set; }
}
