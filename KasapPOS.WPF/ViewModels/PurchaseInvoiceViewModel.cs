using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using KasapPOS.Core;
using KasapPOS.WPF.Helpers;
using KasapPOS.WPF.Services;

namespace KasapPOS.WPF.ViewModels;

public class PurchaseInvoiceViewModel : ViewModelBase
{
    private FormDraftSession? _draft;
    public Task Initialization { get; }

    private string _requestId = Guid.NewGuid().ToString("N");
    private bool _saving;
    public bool CanEdit => !_saving && CanUseDraft;

    private async Task GuardWriteAsync(Func<Task> action)
    {
        if (_saving) return;
        _saving = true;
        OnPropertyChanged(nameof(CanEdit));
        try { await action(); }
        finally { _saving = false; OnPropertyChanged(nameof(CanEdit)); }
    }

    private bool _restoringLines;

    private readonly InternalWriteOperations _operations;
    public PurchaseInvoiceViewModel() : this(new InternalWriteOperations()) { }
    public PurchaseInvoiceViewModel(InternalWriteOperations operations, FormDraftStore? draftStore = null)
    {
        _operations = operations;
        SaveCommand = new RelayCommand(async _ => await SaveAsync());
        AddLineCommand = new RelayCommand(_ => AddLine());
        RemoveLineCommand = new RelayCommand(parameter => RemoveLine(parameter));
        ClearCommand = new RelayCommand(_ => ResetForm(keepSupplier: false));
        RefreshCommand = new RelayCommand(async _ => await LoadAllAsync());
        ApplyFilterCommand = new RelayCommand(async _ => await LoadInvoicesAsync());
        ThisMonthCommand = new RelayCommand(async _ =>
        {
            StartDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            EndDate = DateTime.Today;
            await LoadInvoicesAsync();
        });
        CancelInvoiceCommand = new RelayCommand(async _ => await CancelInvoiceAsync());

        VatRates = new ObservableCollection<decimal> { 0m, 1m, 10m, 20m };
        PaymentMethods = new ObservableCollection<PaymentMethodOption>
        {
            new() { Value = PaymentMethod.Nakit, Name = "Nakit" },
            new() { Value = PaymentMethod.Kart, Name = "Kart" }
        };

        InvoiceDate = DateTime.Today;
        StartDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        EndDate = DateTime.Today;
        SelectedPaymentMethod = PaymentMethod.Nakit;

        _draft = new FormDraftSession(this, DraftForms.Spec("invoice"), () => _requestId, value => _requestId = value, () => _saving, draftStore);
        Initialization = InitializeDraftAsync();
    }

    private async Task InitializeDraftAsync()
    {
        await LoadAllAsync();
        _draft?.Start();
    }

    public ObservableCollection<SupplierOption> Suppliers { get; } = new();
    public ObservableCollection<ProductOption> Products { get; } = new();
    public ObservableCollection<PurchaseInvoiceLineRow> Lines { get; } = new();
    public ObservableCollection<PurchaseInvoiceRow> Invoices { get; } = new();
    public ObservableCollection<decimal> VatRates { get; }
    public ObservableCollection<PaymentMethodOption> PaymentMethods { get; }

    private SupplierOption? _selectedSupplier;
    public SupplierOption? SelectedSupplier
    {
        get => _selectedSupplier;
        set => SetProperty(ref _selectedSupplier, value);
    }

    private string _invoiceNumberText = string.Empty;
    public string InvoiceNumberText
    {
        get => _invoiceNumberText;
        set => SetProperty(ref _invoiceNumberText, value);
    }

    private DateTime? _invoiceDate;
    public DateTime? InvoiceDate
    {
        get => _invoiceDate;
        set => SetProperty(ref _invoiceDate, value);
    }

    private string _notesText = string.Empty;
    public string NotesText
    {
        get => _notesText;
        set => SetProperty(ref _notesText, value);
    }

    private string _paidAmountText = string.Empty;
    public string PaidAmountText
    {
        get => _paidAmountText;
        set
        {
            if (SetProperty(ref _paidAmountText, value))
            {
                OnTotalsChanged();
            }
        }
    }

    private PaymentMethod _selectedPaymentMethod;
    public PaymentMethod SelectedPaymentMethod
    {
        get => _selectedPaymentMethod;
        set => SetProperty(ref _selectedPaymentMethod, value);
    }

    private DateTime? _startDate;
    public DateTime? StartDate
    {
        get => _startDate;
        set => SetProperty(ref _startDate, value);
    }

    private DateTime? _endDate;
    public DateTime? EndDate
    {
        get => _endDate;
        set => SetProperty(ref _endDate, value);
    }

    private PurchaseInvoiceRow? _selectedInvoice;
    public PurchaseInvoiceRow? SelectedInvoice
    {
        get => _selectedInvoice;
        set
        {
            if (SetProperty(ref _selectedInvoice, value))
            {
                OnPropertyChanged(nameof(CanCancelSelected));
            }
        }
    }

    public bool HasSuppliers => Suppliers.Count > 0;
    public bool HasProducts => Products.Count > 0;
    public bool HasInvoices => Invoices.Count > 0;
    public bool CanCancelSelected => SelectedInvoice?.Status == PurchaseInvoiceStatus.Tamamlandi;

    public decimal Subtotal => Math.Round(Lines.Sum(l => l.Net), 2);
    public decimal VatTotal => Math.Round(Lines.Sum(l => l.VatAmount), 2);
    public decimal GrandTotal => Math.Round(Subtotal + VatTotal, 2);
    public decimal PaidAmount => Math.Round(InputParser.ParseDecimal(PaidAmountText), 2);
    public decimal RemainingAmount => Math.Round(GrandTotal - PaidAmount, 2);

    public string GrandTotalText => $"{GrandTotal:N2} ₺";
    public string RemainingText => $"{RemainingAmount:N2} ₺";
    public string InvoiceCountText => $"{Invoices.Count} fatura";
    public string LineSummaryText => $"{Lines.Count} satır • {GrandTotal:N2} ₺";

    public ICommand SaveCommand { get; }
    public ICommand AddLineCommand { get; }
    public ICommand RemoveLineCommand { get; }
    public ICommand ClearCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand ApplyFilterCommand { get; }
    public ICommand ThisMonthCommand { get; }
    public ICommand CancelInvoiceCommand { get; }

    private async Task LoadAllAsync(int? selectInvoiceId = null, bool addStarter = true)
    {
        using var draftPause = _draft?.Pause();
        try
        {
            var supplierId = SelectedSupplier?.Id;
            var start = StartDate;
            var end = EndDate;
            var lineProductIds = Lines.Select(l => l.ProductId).ToList();

            var (suppliers, products, invoices) = await ServiceLocator.RunAsync(async uow =>
            {
                var supplierService = ServiceLocator.CreateSupplierService(uow);
                var productService = ServiceLocator.CreateProductService(uow);
                var supplierTask = supplierService.GetAllSuppliersAsync();
                var productTask = productService.GetAllProductsAsync();
                var invoiceTask = supplierService.GetPurchaseInvoicesAsync(start, end);
                await Task.WhenAll(supplierTask, productTask, invoiceTask);
                return (await supplierTask, await productTask, await invoiceTask);
            });

            Suppliers.Clear();
            foreach (var supplier in suppliers.Where(s => s.IsActive).OrderBy(s => s.Name))
            {
                Suppliers.Add(new SupplierOption
                {
                    Id = supplier.Id,
                    Name = supplier.Name,
                    TotalDebt = supplier.TotalDebt
                });
            }

            Products.Clear();
            foreach (var product in products.Where(p => p.IsActive).OrderBy(p => p.Name))
            {
                Products.Add(new ProductOption
                {
                    Id = product.Id,
                    Name = product.Name,
                    Barcode = product.Barcode,
                    Unit = product.Unit == ProductUnit.Kilogram ? "kg" : "adet",
                    PurchasePrice = product.PurchasePrice,
                    VatRate = product.VatRate,
                    StockQuantity = product.StockQuantity
                });
            }

            _restoringLines = true;
            try
            {
                for (var index = 0; index < Lines.Count && index < lineProductIds.Count; index++)
                {
                    var productId = lineProductIds[index];
                    if (productId > 0 && Products.Any(p => p.Id == productId))
                    {
                        if (Lines[index].ProductId == productId)
                        {
                            // ItemsSource yenilendiğinde ComboBox seçimi düşebiliyor;
                            // bağlamayı yeniden kurmak için önce sıfıra çekilir.
                            Lines[index].ProductId = 0;
                        }

                        Lines[index].ProductId = productId;
                    }
                }
            }
            finally
            {
                _restoringLines = false;
            }

            SelectedSupplier = Suppliers.FirstOrDefault(s => s.Id == supplierId) ?? Suppliers.FirstOrDefault();

            Invoices.Clear();
            foreach (var invoice in invoices)
            {
                Invoices.Add(PurchaseInvoiceRow.FromEntity(invoice));
            }

            SelectedInvoice = selectInvoiceId.HasValue
                ? Invoices.FirstOrDefault(i => i.Id == selectInvoiceId.Value)
                : Invoices.FirstOrDefault();

            if (addStarter && Lines.Count == 0 && Products.Count > 0)
            {
                AddLine();
            }
            else
            {
                RenumberLines();
                OnTotalsChanged();
            }

            OnPropertyChanged(nameof(HasSuppliers));
            OnPropertyChanged(nameof(HasProducts));
            OnPropertyChanged(nameof(HasInvoices));
            OnPropertyChanged(nameof(InvoiceCountText));
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Alış faturası verileri yüklenemedi:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task LoadInvoicesAsync()
    {
        try
        {
            var start = StartDate;
            var end = EndDate;
            var invoices = await ServiceLocator.RunAsync(async uow =>
                (await ServiceLocator.CreateSupplierService(uow)
                    .GetPurchaseInvoicesAsync(start, end)).ToList());

            Invoices.Clear();
            foreach (var invoice in invoices)
            {
                Invoices.Add(PurchaseInvoiceRow.FromEntity(invoice));
            }

            SelectedInvoice = Invoices.FirstOrDefault();
            OnPropertyChanged(nameof(HasInvoices));
            OnPropertyChanged(nameof(InvoiceCountText));
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Alış faturaları yüklenemedi:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void AddLine()
    {
        if (Products.Count == 0)
        {
            NotificationService.Show("Alış faturası için önce ürün eklenmelidir.", "Ürün Yok",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var product = Products.FirstOrDefault(p => Lines.All(l => l.ProductId != p.Id));
        if (product == null)
        {
            NotificationService.Show("Tüm ürünler faturaya eklendi. Aynı ürün birden fazla satırda yer alamaz.",
                "Satır Eklenemiyor", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var line = new PurchaseInvoiceLineRow
        {
            ProductId = product.Id,
            ProductName = product.Name,
            Unit = product.Unit,
            QuantityText = "1",
            UnitCostText = InputParser.ToInputText(product.PurchasePrice, "0.##"),
            VatRate = product.VatRate
        };
        line.PropertyChanged += Line_PropertyChanged;
        Lines.Add(line);
        RenumberLines();
        OnTotalsChanged();
    }

    private void RemoveLine(object? parameter)
    {
        var line = parameter as PurchaseInvoiceLineRow;
        if (line == null)
        {
            return;
        }

        line.PropertyChanged -= Line_PropertyChanged;
        Lines.Remove(line);
        RenumberLines();
        OnTotalsChanged();
    }

    private void Line_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_restoringLines)
        {
            return;
        }

        if (sender is not PurchaseInvoiceLineRow line)
        {
            return;
        }

        if (e.PropertyName == nameof(PurchaseInvoiceLineRow.ProductId))
        {
            var product = Products.FirstOrDefault(p => p.Id == line.ProductId);
            if (product != null)
            {
                line.ProductName = product.Name;
                line.Unit = product.Unit;
                line.UnitCostText = InputParser.ToInputText(product.PurchasePrice, "0.##");
                line.VatRate = product.VatRate;
            }
        }

        if (e.PropertyName is nameof(PurchaseInvoiceLineRow.QuantityText)
            or nameof(PurchaseInvoiceLineRow.UnitCostText)
            or nameof(PurchaseInvoiceLineRow.VatRate))
        {
            OnTotalsChanged();
        }
    }

    private Task SaveAsync() => GuardWriteAsync(SaveAsyncCore);

    private async Task SaveAsyncCore()
    {
        await Initialization;
        if (SelectedSupplier == null)
        {
            NotificationService.Show("Alış faturası için tedarikçi seçilmelidir.", "Eksik Bilgi",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!InvoiceDate.HasValue)
        {
            NotificationService.Show("Fatura tarihi seçilmelidir.", "Eksik Bilgi",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (Lines.Count == 0)
        {
            NotificationService.Show("Alış faturası için en az bir satır ekleyin.", "Eksik Bilgi",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var productIds = new HashSet<int>();
        foreach (var line in Lines)
        {
            if (line.ProductId <= 0)
            {
                NotificationService.Show("Tüm satırlarda ürün seçilmelidir.", "Eksik Bilgi",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!productIds.Add(line.ProductId))
            {
                NotificationService.Show("Aynı ürün faturada birden fazla satırda yer alamaz.", "Tekrarlanan Ürün",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (line.Quantity <= 0)
            {
                NotificationService.Show($"{line.ProductName} için miktar sıfırdan büyük olmalıdır.", "Geçersiz Miktar",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (line.UnitCost < 0)
            {
                NotificationService.Show($"{line.ProductName} için birim maliyet negatif olamaz.", "Geçersiz Maliyet",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (line.VatRate < 0 || line.VatRate > 100)
            {
                NotificationService.Show($"{line.ProductName} için KDV oranı 0 ile 100 arasında olmalıdır.",
                    "Geçersiz KDV", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        if (PaidAmount < 0)
        {
            NotificationService.Show("Peşin ödeme negatif olamaz.", "Geçersiz Tutar",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (PaidAmount > GrandTotal)
        {
            NotificationService.Show($"Peşin ödeme fatura toplamından fazla olamaz.\nFatura toplamı: {GrandTotal:N2} ₺",
                "Geçersiz Tutar", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (Lines.Any(l => !InputParser.IsValidOptionalDate(l.ProductionDateText, l.ProductionDate) ||
            !InputParser.IsValidOptionalDate(l.ExpiresOnText, l.ExpiresOn)))
        {
            NotificationService.Error("Parti tarihlerinden biri geçersiz. Takvimden seçin veya bilinmiyorsa alanı tamamen boş bırakın.");
            return;
        }

        var invoice = new PurchaseInvoice
        {
            SupplierId = SelectedSupplier.Id,
            InvoiceNumber = InvoiceNumberText,
            InvoiceDate = InvoiceDate.Value,
            Notes = NotesText,
            PaidAmount = PaidAmount,
            PaymentMethod = PaidAmount > 0 ? SelectedPaymentMethod : null
        };

        var inputs = Lines.Select(line => new PurchaseInvoiceLineInput
        {
            LotNumber = line.LotNumberText, ProductionDate = line.ProductionDate, ExpiresOn = line.ExpiresOn,
            ProductId = line.ProductId,
            Quantity = line.Quantity,
            UnitCost = line.UnitCost,
            VatRate = line.VatRate
        }).ToList();

        var recorded = false;
        try
        {
            _draft?.BeforeSubmit("PurchaseInvoice");
            var created = await _operations.SaveInvoiceAsync(invoice, inputs, AppSession.CurrentUser?.Id, _requestId);

            recorded = true;
            _draft?.Complete();
            ResetForm(keepSupplier: true, addStarter: false);
            NotificationService.Show(
                $"Alış faturası kaydedildi.\nFatura No: {created.InvoiceNumber}\n" +
                $"Ara toplam: {created.Subtotal:N2} ₺\nKDV: {created.VatAmount:N2} ₺\n" +
                $"Genel toplam: {created.TotalAmount:N2} ₺\nPeşin ödeme: {created.PaidAmount:N2} ₺\n" +
                $"Tedarikçi borcuna eklenen: {created.TotalAmount - created.PaidAmount:N2} ₺",
                "İşlem Başarılı",
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            await LoadAllAsync(created.Id, addStarter: false);
        }
        catch (Exception ex)
        {
            _draft?.RejectConflict(ex);
            NotificationService.Show(recorded
                ? $"Kayıt tamamlandı; ekran yenilenemedi. İşlemi tekrar girmeyin.\n{ex.Message}"
                : $"İşlem tamamlanamadı veya sonucu doğrulanamadı. Form korunuyor; aynı bilgilerle yeniden deneyebilirsiniz.\n{ex.Message}",
                recorded ? "Kayıt Tamamlandı" : "İşlem Kontrolü", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task CancelInvoiceAsync()
    {
        if (SelectedInvoice == null)
        {
            NotificationService.Show("İptal etmek için listeden bir alış faturası seçin.", "Fatura Seçilmedi",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (SelectedInvoice.Status == PurchaseInvoiceStatus.IptalEdildi)
        {
            NotificationService.Show("Seçili alış faturası zaten iptal edilmiş.", "İptal Edilemez",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!NotificationService.Confirm(
                "Alış Faturasını İptal Et",
                $"{SelectedInvoice.InvoiceNumber} numaralı alış faturası iptal edilsin mi?\n\n" +
                "Faturadaki ürün stokları geri alınacak ve tedarikçi bakiyesi düzeltilecektir.",
                "Faturayı İptal Et",
                "Vazgeç",
                ConfirmTone.Danger))
        {
            return;
        }

        var invoiceId = SelectedInvoice.Id;
        try
        {
            await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateSupplierService(uow)
                    .CancelPurchaseInvoiceAsync(invoiceId, "Ekran üzerinden iptal edildi"));

            NotificationService.Show("Alış faturası iptal edildi. Stok ve tedarikçi bakiyesi geri alındı.",
                "İşlem Başarılı", MessageBoxButton.OK, MessageBoxImage.Information);

            await LoadAllAsync(invoiceId);
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Alış faturası iptal edilemedi:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ResetForm(bool keepSupplier, bool addStarter = true)
    {
        using var draftPause = _draft?.Pause();
        if (_draft != null && !_draft.TryReset()) return;
        _requestId = Guid.NewGuid().ToString("N");
        foreach (var line in Lines)
        {
            line.PropertyChanged -= Line_PropertyChanged;
        }

        Lines.Clear();
        InvoiceNumberText = string.Empty;
        InvoiceDate = DateTime.Today;
        NotesText = string.Empty;
        PaidAmountText = string.Empty;
        SelectedPaymentMethod = PaymentMethod.Nakit;
        SelectedInvoice = null;

        if (!keepSupplier)
        {
            SelectedSupplier = Suppliers.FirstOrDefault();
        }

        if (addStarter && Products.Count > 0)
        {
            AddLine();
        }
        else
        {
            OnTotalsChanged();
        }
    }

    private void RenumberLines()
    {
        for (var index = 0; index < Lines.Count; index++)
        {
            Lines[index].LineNumber = index + 1;
        }
    }

    private void OnTotalsChanged()
    {
        OnPropertyChanged(nameof(Subtotal));
        OnPropertyChanged(nameof(VatTotal));
        OnPropertyChanged(nameof(GrandTotal));
        OnPropertyChanged(nameof(PaidAmount));
        OnPropertyChanged(nameof(RemainingAmount));
        OnPropertyChanged(nameof(GrandTotalText));
        OnPropertyChanged(nameof(RemainingText));
        OnPropertyChanged(nameof(LineSummaryText));
    }
}

public class SupplierOption
{
    public int Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public decimal TotalDebt { get; init; }
    public string DisplayName => Name;
    public override string ToString() => Name;
}

public class PurchaseInvoiceLineRow : ViewModelBase
{
    private string _productionDateText = string.Empty, _expiresOnText = string.Empty;
    public string ProductionDateText { get => _productionDateText; set => SetProperty(ref _productionDateText, value); }
    public string ExpiresOnText { get => _expiresOnText; set => SetProperty(ref _expiresOnText, value); }

    private string _lotNumberText = string.Empty;
    private DateTime? _productionDate;
    private DateTime? _expiresOn;
    public string LotNumberText { get => _lotNumberText; set => SetProperty(ref _lotNumberText, value); }
    public DateTime? ProductionDate { get => _productionDate; set => SetProperty(ref _productionDate, value); }
    public DateTime? ExpiresOn { get => _expiresOn; set => SetProperty(ref _expiresOn, value); }
    private int _lineNumber;
    private int _productId;
    private string _productName = string.Empty;
    private string _unit = string.Empty;
    private string _quantityText = "1";
    private string _unitCostText = "0";
    private decimal _vatRate;

    public int LineNumber
    {
        get => _lineNumber;
        set => SetProperty(ref _lineNumber, value);
    }

    public int ProductId
    {
        get => _productId;
        set => SetProperty(ref _productId, value);
    }

    public string ProductName
    {
        get => _productName;
        set => SetProperty(ref _productName, value);
    }

    public string Unit
    {
        get => _unit;
        set => SetProperty(ref _unit, value);
    }

    public string QuantityText
    {
        get => _quantityText;
        set
        {
            if (SetProperty(ref _quantityText, value))
            {
                NotifyCalculatedChanged();
            }
        }
    }

    public string UnitCostText
    {
        get => _unitCostText;
        set
        {
            if (SetProperty(ref _unitCostText, value))
            {
                NotifyCalculatedChanged();
            }
        }
    }

    public decimal VatRate
    {
        get => _vatRate;
        set
        {
            if (SetProperty(ref _vatRate, value))
            {
                NotifyCalculatedChanged();
            }
        }
    }

    private void NotifyCalculatedChanged()
    {
        OnPropertyChanged(nameof(Quantity));
        OnPropertyChanged(nameof(UnitCost));
        OnPropertyChanged(nameof(Net));
        OnPropertyChanged(nameof(VatAmount));
        OnPropertyChanged(nameof(Total));
        OnPropertyChanged(nameof(LineTotalText));
    }

    public decimal Quantity => InputParser.ParseDecimal(QuantityText);
    public decimal UnitCost => InputParser.ParseDecimal(UnitCostText);
    public decimal Net => Math.Round(Quantity * UnitCost, 2);
    public decimal VatAmount => Math.Round(Net * VatRate / 100m, 2);
    public decimal Total => Net + VatAmount;
    public string LineTotalText => $"{Total:N2} ₺";
}

public class PurchaseInvoiceRow
{
    public int Id { get; init; }
    public string InvoiceNumber { get; init; } = string.Empty;
    public string SupplierName { get; init; } = string.Empty;
    public DateTime InvoiceDate { get; init; }
    public decimal Subtotal { get; init; }
    public decimal VatAmount { get; init; }
    public decimal TotalAmount { get; init; }
    public decimal PaidAmount { get; init; }
    public PurchaseInvoiceStatus Status { get; init; }

    public string DateText => InvoiceDate.ToString("dd.MM.yyyy");
    public string TotalText => $"{TotalAmount:N2} ₺";
    public string PaidText => $"{PaidAmount:N2} ₺";
    public string DebtText => Status == PurchaseInvoiceStatus.IptalEdildi
        ? "-"
        : $"{Math.Max(0, TotalAmount - PaidAmount):N2} ₺";
    public string StatusText => Status == PurchaseInvoiceStatus.IptalEdildi
        ? "İptal Edildi"
        : "Tamamlandı";
    public bool IsCancelled => Status == PurchaseInvoiceStatus.IptalEdildi;

    public static PurchaseInvoiceRow FromEntity(PurchaseInvoice invoice) => new()
    {
        Id = invoice.Id,
        InvoiceNumber = invoice.InvoiceNumber,
        SupplierName = invoice.Supplier?.Name ?? string.Empty,
        InvoiceDate = invoice.InvoiceDate,
        Subtotal = invoice.Subtotal,
        VatAmount = invoice.VatAmount,
        TotalAmount = invoice.TotalAmount,
        PaidAmount = invoice.PaidAmount,
        Status = invoice.Status
    };
}
