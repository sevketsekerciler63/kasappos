using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using KasapPOS.Core;
using KasapPOS.WPF.Helpers;
using KasapPOS.WPF.Services;

namespace KasapPOS.WPF.ViewModels;

public class StockEntryViewModel : ViewModelBase
{
    private bool _saving;
    private string _requestId = Guid.NewGuid().ToString("N");
    private readonly InternalWriteOperations _operations;
    private readonly FormDraftSession _draft;
    public Task Initialization { get; }
    public bool CanEdit => !_saving && CanUseDraft;
    public StockEntryViewModel() : this(new InternalWriteOperations()) { }
    public StockEntryViewModel(InternalWriteOperations operations, FormDraftStore? draftStore = null)
    {
        _operations = operations;
        AddLineCommand = new RelayCommand(_ => AddLine());
        RemoveLineCommand = new RelayCommand(parameter => RemoveLine(parameter));
        SaveCommand = new RelayCommand(async _ => await SaveGuardedAsync(), _ => CanEdit);
        RefreshCommand = new RelayCommand(async _ => await LoadProductsAsync());
        ClearCommand = new RelayCommand(_ => ClearLines());

        _draft = new FormDraftSession(this, DraftForms.Spec("stock"), () => _requestId, key => _requestId = key, () => _saving, draftStore);
        Initialization = InitializeDraftAsync();
    }

    private async Task InitializeDraftAsync() { await LoadProductsAsync(); _draft.Start(); }

    public ObservableCollection<ProductOption> Products { get; } = new();
    public ObservableCollection<StockEntryLineRow> Lines { get; } = new();

    private string _invoiceNumberText = string.Empty;
    public string InvoiceNumberText
    {
        get => _invoiceNumberText;
        set => SetProperty(ref _invoiceNumberText, value);
    }

    private string _notesText = string.Empty;
    public string NotesText
    {
        get => _notesText;
        set => SetProperty(ref _notesText, value);
    }

    private StockEntryLineRow? _selectedLine;
    public StockEntryLineRow? SelectedLine
    {
        get => _selectedLine;
        set => SetProperty(ref _selectedLine, value);
    }

    public bool HasProducts => Products.Count > 0;
    public bool HasLines => Lines.Count > 0;
    public decimal TotalCost => Lines.Sum(l => l.TotalCost);
    public decimal TotalQuantity => Lines.Sum(l => l.Quantity);

    public string QuantitySummary => string.Join(" + ", Lines.Where(l => l.ProductId > 0).GroupBy(l => l.Unit)
        .Select(group => $"{group.Sum(l => l.Quantity):N3} {group.Key}"));
    public string SummaryText => $"{Lines.Count} satır • {QuantitySummary} • {TotalCost:N2} ₺";

    public ICommand AddLineCommand { get; }
    public ICommand RemoveLineCommand { get; }
    public ICommand SaveCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand ClearCommand { get; }

    private async Task LoadProductsAsync(bool addStarter = true)
    {
        using var draftPause = _draft?.Pause();
        var products = await ServiceLocator.RunAsync(async uow =>
            (await ServiceLocator.CreateProductService(uow).GetAllProductsAsync()).ToList());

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
                StockQuantity = product.StockQuantity
            });
        }

        OnPropertyChanged(nameof(HasProducts));
        if (addStarter && Lines.Count == 0 && Products.Count > 0)
        {
            AddLine();
        }
    }

    private void AddLine()
    {
        if (Products.Count == 0)
        {
            NotificationService.Show("Stok girişi için önce ürün eklenmelidir.", "Ürün Yok",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var first = Products[0];
        var line = new StockEntryLineRow
        {
            ProductId = first.Id,
            ProductName = first.Name,
            Unit = first.Unit,
            QuantityText = "1",
            UnitCostText = first.PurchasePrice.ToString("0.##")
        };
        line.PropertyChanged += Line_PropertyChanged;
        Lines.Add(line);
        SelectedLine = line;
        OnTotalsChanged();
    }

    private void RemoveLine(object? parameter)
    {
        var line = parameter as StockEntryLineRow ?? SelectedLine;
        if (line == null)
        {
            return;
        }

        line.PropertyChanged -= Line_PropertyChanged;
        Lines.Remove(line);
        SelectedLine = Lines.LastOrDefault();
        OnTotalsChanged();
    }

    private void Line_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not StockEntryLineRow line)
        {
            return;
        }

        if (e.PropertyName == nameof(StockEntryLineRow.ProductId))
        {
            var product = Products.FirstOrDefault(p => p.Id == line.ProductId);
            if (product != null)
            {
                line.ProductName = product.Name;
                line.Unit = product.Unit;
                line.UnitCostText = product.PurchasePrice.ToString("0.##");
            }
        }

        if (e.PropertyName is nameof(StockEntryLineRow.QuantityText) or nameof(StockEntryLineRow.UnitCostText))
        {
            OnTotalsChanged();
        }
    }

    private async Task SaveGuardedAsync()
    {
        if (_saving) return;
        _saving = true; OnPropertyChanged(nameof(CanEdit)); CommandManager.InvalidateRequerySuggested();
        try { await SaveAsync(); }
        finally { _saving = false; OnPropertyChanged(nameof(CanEdit)); CommandManager.InvalidateRequerySuggested(); }
    }

    private async Task SaveAsync()
    {
        await Initialization;
        if (Lines.Count == 0)
        {
            NotificationService.Show("En az bir stok giriş satırı ekleyin.", "Uyarı",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var stockLines = new List<StockEntryLine>();
        foreach (var line in Lines)
        {
            if (line.ProductId <= 0)
            {
                NotificationService.Show("Tüm satırlarda ürün seçilmelidir.", "Eksik Bilgi",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var quantity = InputParser.ParseDecimal(line.QuantityText);
            var unitCost = InputParser.ParseDecimal(line.UnitCostText);
            if (quantity <= 0)
            {
                NotificationService.Show($"{line.ProductName} için miktar sıfırdan büyük olmalıdır.", "Geçersiz Miktar",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (unitCost < 0)
            {
                NotificationService.Show($"{line.ProductName} için birim maliyet negatif olamaz.", "Geçersiz Maliyet",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!InputParser.IsValidOptionalDate(line.ProductionDateText, line.ProductionDate) ||
                !InputParser.IsValidOptionalDate(line.ExpiresOnText, line.ExpiresOn))
            {
                NotificationService.Error("Parti tarihi geçersiz. Takvimden seçin veya alanı tamamen boş bırakın.");
                return;
            }

            stockLines.Add(new StockEntryLine
            {
                LotNumber = line.LotNumberText, ProductionDate = line.ProductionDate, ExpiresOn = line.ExpiresOn,
                ProductId = line.ProductId,
                Quantity = quantity,
                UnitCost = unitCost
            });
        }

        var committed = false;
        try
        {
            var invoice = InvoiceNumberText;
            var notes = NotesText;
            var quantities = QuantitySummary;
            _draft.BeforeSubmit("StockReceipt");
            var result = await _operations.ReceiveStockAsync(stockLines, invoice, notes, AppSession.CurrentUser?.Id, _requestId);
            committed = true;
            _draft.Complete();
            ClearLines(false);

            NotificationService.Show(
                $"Stok girişi kaydedildi.\nReferans: {result.ReferenceNumber}\n" +
                $"Satır: {result.LineCount}\nMiktarlar: {quantities}\n" +
                $"Toplam maliyet: {result.TotalCost:N2} ₺",
                "İşlem Başarılı",
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            await LoadProductsAsync(false);
        }
        catch (Exception ex)
        {
            _draft.RejectConflict(ex);
            NotificationService.Show(committed ? $"Stok girişi kaydedildi ancak ürünler yenilenemedi. Yeniden kaydetmeyin; listeyi yenileyin.\n{ex.Message}" : $"Stok girişi kaydedilemedi:\n{ex.Message}", "Stok Girişi",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ClearLines(bool addStarter = true)
    {
        using var draftPause = _draft?.Pause();
        if (_draft != null && !_draft.TryReset()) return;
        _requestId = Guid.NewGuid().ToString("N");
        foreach (var line in Lines)
        {
            line.PropertyChanged -= Line_PropertyChanged;
        }

        Lines.Clear();
        SelectedLine = null;
        InvoiceNumberText = string.Empty;
        NotesText = string.Empty;
        OnTotalsChanged();
        if (addStarter && Products.Count > 0)
        {
            AddLine();
        }
    }

    private void OnTotalsChanged()
    {
        OnPropertyChanged(nameof(HasLines));
        OnPropertyChanged(nameof(TotalCost));
        OnPropertyChanged(nameof(TotalQuantity));
        OnPropertyChanged(nameof(QuantitySummary));
        OnPropertyChanged(nameof(SummaryText));
    }
}

public class ProductOption
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Barcode { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public decimal PurchasePrice { get; set; }
    public decimal VatRate { get; set; }
    public decimal StockQuantity { get; set; }
    public string DisplayName => $"{Name} ({Barcode})";
    public override string ToString() => Name;
}

public class StockEntryLineRow : ViewModelBase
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
    private int _productId;
    private string _productName = string.Empty;
    private string _unit = string.Empty;
    private string _quantityText = "1";
    private string _unitCostText = "0";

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
                OnPropertyChanged(nameof(Quantity));
                OnPropertyChanged(nameof(TotalCost));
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
                OnPropertyChanged(nameof(UnitCost));
                OnPropertyChanged(nameof(TotalCost));
            }
        }
    }

    public decimal Quantity => InputParser.ParseDecimal(QuantityText);
    public decimal UnitCost => InputParser.ParseDecimal(UnitCostText);
    public decimal TotalCost => Math.Round(Quantity * UnitCost, 2);
}
