using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using KasapPOS.Core;
using KasapPOS.WPF.Helpers;
using KasapPOS.WPF.Services;

namespace KasapPOS.WPF.ViewModels;

public class CarcassViewModel : ViewModelBase
{
    private FormDraftSession? _draft;
    public Task Initialization { get; }

    private string _productionDateText = string.Empty, _expiresOnText = string.Empty;
    public string ProductionDateText { get => _productionDateText; set => SetProperty(ref _productionDateText, value); }
    public string ExpiresOnText { get => _expiresOnText; set => SetProperty(ref _expiresOnText, value); }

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

    private readonly InternalWriteOperations _operations;
    public CarcassViewModel() : this(new InternalWriteOperations()) { }
    public CarcassViewModel(InternalWriteOperations operations, FormDraftStore? draftStore = null)
    {
        _operations = operations;
        AddCutCommand = new RelayCommand(_ => AddCut());
        RemoveCutCommand = new RelayCommand(parameter => RemoveCut(parameter));
        SaveCommand = new RelayCommand(async _ => await SaveAsync());
        RefreshCommand = new RelayCommand(async _ => await LoadAsync());
        ClearCommand = new RelayCommand(_ => ClearForm());
        CancelBatchCommand = new RelayCommand(async _ => await CancelBatchAsync());

        EntryDate = DateTime.Today;
        _draft = new FormDraftSession(this, DraftForms.Spec("carcass"), () => _requestId, value => _requestId = value, () => _saving, draftStore);
        Initialization = InitializeDraftAsync();
    }

    private async Task InitializeDraftAsync()
    {
        await LoadAsync();
        _draft?.Start();
    }

    public ObservableCollection<ProductOption> Products { get; } = new();
    public ObservableCollection<CarcassCutRow> Cuts { get; } = new();
    public ObservableCollection<CarcassBatchListItem> Batches { get; } = new();
    public ObservableCollection<CarcassCutListItem> BatchCuts { get; } = new();

    public ObservableCollection<CarcassSourceOption> Sources { get; } = new();
    public IEnumerable<ProductOption> CutProducts => Products.Where(p => !UseInvoiceSource || p.Id != SelectedSource?.ProductId);
    private bool _useInvoiceSource = true;
    public bool UseInvoiceSource
    {
        get => _useInvoiceSource;
        set
        {
            if (!SetProperty(ref _useInvoiceSource, value)) return;
            SelectedSource = null;
            SupplierNameText = string.Empty;
            PurchasePricePerKgText = "0";
            OnPropertyChanged(nameof(SourceSummary));
            OnPropertyChanged(nameof(CutProducts));
        }
    }
    private CarcassSourceOption? _selectedSource;
    public CarcassSourceOption? SelectedSource
    {
        get => _selectedSource;
        set
        {
            if (!SetProperty(ref _selectedSource, value)) return;
            if (UseInvoiceSource)
            {
                SupplierNameText = value?.SupplierName ?? string.Empty;
                PurchasePricePerKgText = InputParser.ToInputText(value?.CostPerKg ?? 0, "0.####");
            }
            OnPropertyChanged(nameof(SourceSummary));
            OnPropertyChanged(nameof(CutProducts));
        }
    }
    public string SourceSummary => !UseInvoiceSource
        ? "Faturasız giriş yeni stok oluşturur; tedarikçi borcu oluşturmaz. Aynı alım için alış faturası da girmeyin."
        : SelectedSource == null
            ? "Alış faturasından bir kg satırı seçin. Önce ham karkası faturayla alın; burada o stok parçalanır."
            : SelectedSource.Summary + " • Maliyet mevcut stok ortalamasıdır; kayıt anında güncellenir. Borç tekrar oluşturulmaz.";

    private string _lotNumberText = string.Empty;
    private DateTime? _productionDate;
    private DateTime? _expiresOn;
    public string LotNumberText { get => _lotNumberText; set => SetProperty(ref _lotNumberText, value); }
    public DateTime? ProductionDate { get => _productionDate; set => SetProperty(ref _productionDate, value); }
    public DateTime? ExpiresOn { get => _expiresOn; set => SetProperty(ref _expiresOn, value); }

    private string _batchNumberText = string.Empty;
    public string BatchNumberText
    {
        get => _batchNumberText;
        set => SetProperty(ref _batchNumberText, value);
    }

    private string _carcassTypeText = "Dana Karkas";
    public string CarcassTypeText
    {
        get => _carcassTypeText;
        set => SetProperty(ref _carcassTypeText, value);
    }

    private string _supplierNameText = string.Empty;
    public string SupplierNameText
    {
        get => _supplierNameText;
        set => SetProperty(ref _supplierNameText, value);
    }

    private DateTime? _entryDate = DateTime.Today;
    public DateTime? EntryDate
    {
        get => _entryDate;
        set => SetProperty(ref _entryDate, value);
    }

    private string _grossWeightText = "0";
    public string GrossWeightText
    {
        get => _grossWeightText;
        set
        {
            if (SetProperty(ref _grossWeightText, value))
            {
                OnTotalsChanged();
            }
        }
    }

    private string _purchasePricePerKgText = "0";
    public string PurchasePricePerKgText
    {
        get => _purchasePricePerKgText;
        set
        {
            if (SetProperty(ref _purchasePricePerKgText, value))
            {
                OnTotalsChanged();
            }
        }
    }

    private string _notesText = string.Empty;
    public string NotesText
    {
        get => _notesText;
        set => SetProperty(ref _notesText, value);
    }

    private CarcassCutRow? _selectedCut;
    public CarcassCutRow? SelectedCut
    {
        get => _selectedCut;
        set => SetProperty(ref _selectedCut, value);
    }

    private CarcassBatchListItem? _selectedBatch;
    public CarcassBatchListItem? SelectedBatch
    {
        get => _selectedBatch;
        set
        {
            if (SetProperty(ref _selectedBatch, value))
            {
                LoadSelectedBatchDetails();
            }
        }
    }

    private string _cancelReasonText = string.Empty;
    public string CancelReasonText
    {
        get => _cancelReasonText;
        set => SetProperty(ref _cancelReasonText, value);
    }

    public decimal GrossWeight => InputParser.ParseDecimal(GrossWeightText);
    public decimal PurchasePricePerKg => InputParser.ParseDecimal(PurchasePricePerKgText);
    public decimal TotalCost => Math.Round(GrossWeight * PurchasePricePerKg, 2);
    public decimal TotalCutWeight => Cuts.Sum(c => c.Weight);
    public decimal WasteWeight => Math.Max(0, GrossWeight - TotalCutWeight);
    public decimal YieldPercent => GrossWeight > 0
        ? Math.Round(TotalCutWeight / GrossWeight * 100m, 2)
        : 0m;
    public decimal AllocatedCostPerKg => TotalCutWeight > 0
        ? Math.Round(TotalCost / TotalCutWeight, 2)
        : 0m;

    public string SummaryText =>
        $"{Cuts.Count} parça • {TotalCutWeight:N3} kg • fire {WasteWeight:N3} kg • randıman %{YieldPercent:N1}";

    public bool HasBatches => Batches.Count > 0;
    public bool HasBatchCuts => BatchCuts.Count > 0;
    public bool CanCancelBatch => SelectedBatch is { IsCancelled: false };

    public string SelectedBatchTitle => SelectedBatch == null
        ? "Parti seçilmedi"
        : $"{SelectedBatch.BatchNumber} • {SelectedBatch.CarcassType}";

    public string SelectedBatchSummary
    {
        get
        {
            if (SelectedBatch == null)
            {
                return "Detayları görmek için soldaki listeden bir parti seçin.";
            }

            var supplier = string.IsNullOrWhiteSpace(SelectedBatch.SupplierName)
                ? string.Empty
                : $" • Tedarikçi: {SelectedBatch.SupplierName}";
            var status = SelectedBatch.IsCancelled
                ? $" • İPTAL ({SelectedBatch.CancelReason})"
                : string.Empty;

            return $"{SelectedBatch.EntryDate:dd.MM.yyyy} • Brüt {SelectedBatch.GrossWeight:N3} kg • " +
                   $"Parça {SelectedBatch.CutWeight:N3} kg • Fire {SelectedBatch.WasteWeight:N3} kg • " +
                   $"Randıman %{SelectedBatch.YieldPercent:N1} • Maliyet {SelectedBatch.CostPerKg:N2} ₺/kg" +
                   supplier + $" • Kaynak: {SelectedBatch.SourceText}" + status;
        }
    }

    public ICommand AddCutCommand { get; }
    public ICommand RemoveCutCommand { get; }
    public ICommand SaveCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand ClearCommand { get; }
    public ICommand CancelBatchCommand { get; }

    private async Task LoadAsync(int? selectBatchId = null, bool addStarter = true)
    {
        using var draftPause = _draft?.Pause();
        try
        {
            var selectedBatchId = selectBatchId ?? SelectedBatch?.Id;

            var cutIds = Cuts.Select(c => c.ProductId).ToList();
            var sourceId = SelectedSource?.PurchaseInvoiceItemId;
            var previousSource = SelectedSource;
            var (products, batches, sources) = await ServiceLocator.RunAsync(async uow =>
            {
                var productService = ServiceLocator.CreateProductService(uow);
                var carcassService = ServiceLocator.CreateCarcassService(uow);

                var productList = (await productService.GetAllProductsAsync())
                    .Where(p => p.IsActive && p.Unit == ProductUnit.Kilogram)
                    .OrderBy(p => p.Name)
                    .ToList();
                var batchList = (await carcassService.GetBatchesAsync()).ToList();
                return (productList, batchList, await carcassService.GetSourceOptionsAsync());
            });

            Products.Clear();
            foreach (var product in products)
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

            Sources.Clear();
            foreach (var option in sources) Sources.Add(option);
            // An uncertain completed request may have consumed the final source quantity.
            // Keep its selected source available so the same request can still be retried.
            if (sourceId.HasValue && Sources.All(o => o.PurchaseInvoiceItemId != sourceId) && previousSource != null)
                Sources.Add(previousSource);
            SelectedSource = Sources.FirstOrDefault(o => o.PurchaseInvoiceItemId == sourceId);
            OnPropertyChanged(nameof(CutProducts));
            OnPropertyChanged(nameof(SourceSummary));
            for (var index = 0; index < Cuts.Count && index < cutIds.Count; index++)
            {
                if (CutProducts.All(p => p.Id != cutIds[index])) continue;
                Cuts[index].ProductId = 0;
                Cuts[index].ProductId = cutIds[index];
            }

            Batches.Clear();
            foreach (var batch in batches)
            {
                Batches.Add(new CarcassBatchListItem
                {
                    Id = batch.Id,
                    BatchNumber = batch.BatchNumber,
                    PurchaseInvoiceItemId = batch.PurchaseInvoiceItemId,
                    SourceInvoiceNumber = batch.SourceInvoiceNumber,
                    SourceProductName = batch.SourceProductName,
                    EntryDate = batch.EntryDate,
                    CarcassType = batch.CarcassType,
                    SupplierName = batch.SupplierName,
                    GrossWeight = batch.GrossWeight,
                    CutWeight = batch.CutWeight,
                    WasteWeight = batch.WasteWeight,
                    YieldPercent = batch.YieldPercent,
                    TotalCost = batch.TotalCost,
                    CostPerKg = batch.CostPerKg,
                    IsCancelled = batch.IsCancelled,
                    CancelReason = batch.CancelReason,
                    Cuts = batch.Cuts.OrderBy(c => c.Id).ToList()
                });
            }

            OnPropertyChanged(nameof(HasBatches));
            SelectedBatch = Batches.FirstOrDefault(b => b.Id == selectedBatchId);

            if (addStarter && Cuts.Count == 0 && Products.Count > 0)
            {
                AddCut();
            }
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Karkas verileri yüklenemedi:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void AddCut()
    {
        if (Products.Count == 0)
        {
            NotificationService.Show(
                "Karkas parçalama için kilogram biriminde en az bir aktif ürün gereklidir.\n" +
                "Ürünler ekranından kg ürünü ekleyin.",
                "Ürün Yok",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var available = CutProducts.FirstOrDefault(p => Cuts.All(c => c.ProductId != p.Id));
        if (available == null)
        {
            NotificationService.Show("Kaynak karkas dışında kullanılabilecek başka kg ürün kalmadı. Parçalar için ayrı ürün kartı ekleyin.", "Uyarı",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var row = new CarcassCutRow
        {
            ProductId = available.Id,
            ProductName = available.Name,
            WeightText = "1"
        };
        row.PropertyChanged += Cut_PropertyChanged;
        Cuts.Add(row);
        SelectedCut = row;
        OnTotalsChanged();
    }

    private void RemoveCut(object? parameter)
    {
        var row = parameter as CarcassCutRow ?? SelectedCut;
        if (row == null)
        {
            return;
        }

        row.PropertyChanged -= Cut_PropertyChanged;
        Cuts.Remove(row);
        SelectedCut = Cuts.LastOrDefault();
        OnTotalsChanged();
    }

    private void Cut_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CarcassCutRow.ProductId) && sender is CarcassCutRow row)
        {
            var product = Products.FirstOrDefault(p => p.Id == row.ProductId);
            if (product != null)
            {
                row.ProductName = product.Name;
            }
        }

        if (e.PropertyName == nameof(CarcassCutRow.WeightText))
        {
            OnTotalsChanged();
        }
    }

    private Task SaveAsync() => GuardWriteAsync(SaveAsyncCore);

    private async Task SaveAsyncCore()
    {
        await Initialization;
        var validationError = ValidateForm();
        if (validationError != null)
        {
            NotificationService.Show(validationError, "Eksik veya Geçersiz Bilgi",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var batch = new CarcassBatch
        {
            LotNumber = LotNumberText, ProductionDate = ProductionDate, ExpiresOn = ExpiresOn,
            PurchaseInvoiceItemId = UseInvoiceSource ? SelectedSource?.PurchaseInvoiceItemId : null,
            BatchNumber = BatchNumberText.Trim(),
            CarcassType = CarcassTypeText.Trim(),
            SupplierName = SupplierNameText,
            EntryDate = EntryDate ?? DateTime.Today,
            GrossWeight = GrossWeight,
            PurchasePricePerKg = PurchasePricePerKg,
            Notes = NotesText
        };

        var cuts = Cuts.Select(c => new CarcassCutInput
        {
            ProductId = c.ProductId,
            Weight = c.Weight
        }).ToList();

        var recorded = false;
        try
        {
            _draft?.BeforeSubmit("CarcassBatch");
            var created = await _operations.SaveBatchAsync(batch, cuts, _requestId);

            recorded = true;
            _draft?.Complete();
            ClearForm(keepCuts: false, addStarter: false);
            if (created.IsCancelled)
            {
                NotificationService.Show("Bu istek daha önce kaydedilmiş ve iptal edilmiş. Yeni stok hareketi oluşturulmadı.",
                    "Önceki İşlem İptal Edilmiş", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            else
            {
                var sourceText = created.PurchaseInvoiceItemId.HasValue
                    ? $"Kaynak: {created.SourceInvoiceNumber} / {created.SourceProductName}\nHam stoktan düşülen: {created.GrossWeight:N3} kg. Tedarikçi borcu tekrar oluşturulmadı.\n"
                    : "Faturasız doğrudan stok girişi.\n";
                NotificationService.Show(
                    $"Karkas partisi kaydedildi ve parçalar stoğa eklendi.\n\n" + sourceText +
                    $"Parti No: {created.BatchNumber}\n" +
                    $"Brüt: {created.GrossWeight:N3} kg • Parça: {created.CutWeight:N3} kg\n" +
                    $"Fire: {created.WasteWeight:N3} kg • Randıman: %{created.YieldPercent:N1}\n" +
                    $"Toplam maliyet: {created.TotalCost:N2} ₺\n" +
                    $"Parça maliyeti: {created.CostPerKg:N2} ₺/kg",
                    "İşlem Başarılı", MessageBoxButton.OK, MessageBoxImage.Information);
            }

            await LoadAsync(created.Id, addStarter: false);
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

    private string? ValidateForm()
    {
        if (!InputParser.IsValidOptionalDate(ProductionDateText, ProductionDate) || !InputParser.IsValidOptionalDate(ExpiresOnText, ExpiresOn))
            return "Parti tarihi geçersiz. Takvimden seçin veya bilinmiyorsa alanı tamamen boş bırakın.";
        if (UseInvoiceSource && SelectedSource == null)
            return "Faturalı stoktan parçalamak için kaynak fatura satırını seçin.";
        if (UseInvoiceSource && Cuts.Any(c => c.ProductId == SelectedSource?.ProductId))
            return "Kaynak karkası çıkan parça olarak seçmeyin; ayrı parça ürünleri kullanın.";
        if (string.IsNullOrWhiteSpace(CarcassTypeText))
        {
            return "Karkas türü girilmelidir. Örnek: Dana Karkas, Kuzu Karkas.";
        }

        if (GrossWeight <= 0)
        {
            return "Brüt karkas ağırlığı sıfırdan büyük olmalıdır.";
        }

        if (PurchasePricePerKg < 0)
        {
            return "Karkas alış fiyatı negatif olamaz.";
        }

        if (Cuts.Count == 0)
        {
            return "En az bir parçalama satırı ekleyin.";
        }

        if (Cuts.Any(c => c.ProductId <= 0))
        {
            return "Tüm parçalama satırlarında ürün seçilmelidir.";
        }

        if (Cuts.Any(c => c.Weight <= 0))
        {
            return "Parça ağırlıkları sıfırdan büyük olmalıdır.";
        }

        if (Cuts.GroupBy(c => c.ProductId).Any(g => g.Count() > 1))
        {
            return "Aynı ürün birden fazla parçalama satırında yer alamaz.";
        }

        if (TotalCutWeight > GrossWeight)
        {
            return $"Parça ağırlıkları brüt ağırlığı aşamaz.\n" +
                   $"Brüt: {GrossWeight:N3} kg • Parçalar: {TotalCutWeight:N3} kg";
        }

        return null;
    }

    private async Task CancelBatchAsync()
    {
        if (SelectedBatch == null)
        {
            NotificationService.Show("İptal edilecek partiyi listeden seçin.", "Uyarı",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (SelectedBatch.IsCancelled)
        {
            NotificationService.Show("Bu parti zaten iptal edilmiş.", "Uyarı",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!NotificationService.Confirm(
                "Karkas Partisini İptal Et",
                $"{SelectedBatch.BatchNumber} numaralı karkas partisi iptal edilecek.\n\n" +
                "Parça stokları ve maliyetleri geri alınacak. Faturaya bağlı partide kaynak karkas stoğu geri eklenecek. " +
                "Parça stoğu yetersizse iptal engellenir.\n\nDevam edilsin mi?",
                "Partiyi İptal Et",
                "Vazgeç",
                ConfirmTone.Danger))
        {
            return;
        }

        try
        {
            var batchId = SelectedBatch.Id;
            var reason = CancelReasonText;
            await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateCarcassService(uow).CancelBatchAsync(batchId, reason));

            NotificationService.Show(
                "Karkas partisi iptal edildi. Parça stokları ve ürün maliyetleri geri alındı.",
                "İşlem Başarılı",
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            CancelReasonText = string.Empty;
            await LoadAsync(batchId);
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Karkas partisi iptal edilemedi:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ClearForm(bool keepCuts = false, bool addStarter = true)
    {
        using var draftPause = _draft?.Pause();
        if (_draft != null && !_draft.TryReset()) return;
        _requestId = Guid.NewGuid().ToString("N");
        SelectedSource = null;
        LotNumberText = string.Empty; ProductionDate = null; ExpiresOn = null;
        ProductionDateText = string.Empty; ExpiresOnText = string.Empty;
        BatchNumberText = string.Empty;
        CarcassTypeText = "Dana Karkas";
        SupplierNameText = string.Empty;
        EntryDate = DateTime.Today;
        GrossWeightText = "0";
        PurchasePricePerKgText = "0";
        NotesText = string.Empty;

        if (!keepCuts)
        {
            foreach (var row in Cuts)
            {
                row.PropertyChanged -= Cut_PropertyChanged;
            }

            Cuts.Clear();
            SelectedCut = null;
            OnTotalsChanged();
            if (addStarter && Products.Count > 0)
            {
                AddCut();
            }
        }
    }

    private void LoadSelectedBatchDetails()
    {
        BatchCuts.Clear();
        if (SelectedBatch != null)
        {
            foreach (var cut in SelectedBatch.Cuts.OrderBy(c => c.Id))
            {
                BatchCuts.Add(new CarcassCutListItem
                {
                    ProductName = cut.ProductName,
                    Weight = cut.Weight,
                    CostPerKg = cut.CostPerKg,
                    TotalCost = cut.TotalCost
                });
            }
        }

        OnPropertyChanged(nameof(SelectedBatchTitle));
        OnPropertyChanged(nameof(SelectedBatchSummary));
        OnPropertyChanged(nameof(CanCancelBatch));
        OnPropertyChanged(nameof(HasBatchCuts));
    }

    private void OnTotalsChanged()
    {
        OnPropertyChanged(nameof(GrossWeight));
        OnPropertyChanged(nameof(PurchasePricePerKg));
        OnPropertyChanged(nameof(TotalCost));
        OnPropertyChanged(nameof(TotalCutWeight));
        OnPropertyChanged(nameof(WasteWeight));
        OnPropertyChanged(nameof(YieldPercent));
        OnPropertyChanged(nameof(AllocatedCostPerKg));
        OnPropertyChanged(nameof(SummaryText));
    }
}

public class CarcassCutRow : ViewModelBase
{
    private int _productId;
    private string _productName = string.Empty;
    private string _weightText = "1";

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

    public string WeightText
    {
        get => _weightText;
        set
        {
            if (SetProperty(ref _weightText, value))
            {
                OnPropertyChanged(nameof(Weight));
            }
        }
    }

    public decimal Weight => InputParser.ParseDecimal(WeightText);
}

public class CarcassBatchListItem
{
    public int Id { get; set; }
    public string BatchNumber { get; set; } = string.Empty;
    public DateTime EntryDate { get; set; }
    public string CarcassType { get; set; } = string.Empty;
    public string? SupplierName { get; set; }
    public decimal GrossWeight { get; set; }
    public decimal CutWeight { get; set; }
    public decimal WasteWeight { get; set; }
    public decimal YieldPercent { get; set; }
    public decimal TotalCost { get; set; }
    public decimal CostPerKg { get; set; }
    public bool IsCancelled { get; set; }
    public string? CancelReason { get; set; }
    public IReadOnlyList<CarcassCut> Cuts { get; set; } = Array.Empty<CarcassCut>();

    public int? PurchaseInvoiceItemId { get; set; }
    public string? SourceInvoiceNumber { get; set; }
    public string? SourceProductName { get; set; }
    public string SourceText => PurchaseInvoiceItemId.HasValue
        ? $"{SourceInvoiceNumber} / {SourceProductName}" : "Faturasız / eski kayıt";
    public string StatusText => IsCancelled ? "İptal Edildi" : "Tamamlandı";
}

public class CarcassCutListItem
{
    public string ProductName { get; set; } = string.Empty;
    public decimal Weight { get; set; }
    public decimal CostPerKg { get; set; }
    public decimal TotalCost { get; set; }
}
