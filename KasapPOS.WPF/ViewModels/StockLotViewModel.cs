using System.Collections.ObjectModel;
using System.Windows.Input;
using KasapPOS.Core;
using KasapPOS.Services;
using KasapPOS.WPF.Helpers;
using KasapPOS.WPF.Services;

namespace KasapPOS.WPF.ViewModels;

public class StockLotViewModel : ViewModelBase
{
    private FormDraftSession? _draft;
    public Task Initialization { get; }

    private string _disposalRequestId = Guid.NewGuid().ToString("N");
    private bool _busy;
    private string _search = string.Empty, _reason = string.Empty, _disposalQuantity = string.Empty;
    private StockLotRow? _selected;
    private List<StockLotRow> _all = [];
    private readonly InternalWriteOperations _operations;
    public StockLotViewModel() : this(new InternalWriteOperations()) { }
    public StockLotViewModel(InternalWriteOperations operations, FormDraftStore? draftStore = null)
    {
        _operations = operations;
        ClearActionCommand = new RelayCommand(_ =>
        {
            if (_busy) return;
            using var draftPause = _draft?.Pause();
            if (_draft != null && !_draft.TryReset()) return;
            _disposalRequestId = Guid.NewGuid().ToString("N");
            ReasonText = string.Empty; DisposalQuantityText = string.Empty;
        });
        RefreshCommand = new RelayCommand(async _ => await LoadAsync());
        HoldCommand = new RelayCommand(async _ => await SetHoldAsync(true));
        DisposeCommand = new RelayCommand(async _ => await DisposeAsync());
        ReleaseCommand = new RelayCommand(async _ => await SetHoldAsync(false));
        _draft = new FormDraftSession(this, DraftForms.Spec("disposal"), () => _disposalRequestId, value => _disposalRequestId = value, () => _busy, draftStore);
        Initialization = InitializeDraftAsync();
    }
    public bool CanEdit => !_busy && CanUseDraft;
    private async Task InitializeDraftAsync()
    {
        await LoadAsync();
        _draft?.Start();
    }

    public ObservableCollection<StockLotRow> Lots { get; } = new();
    public ObservableCollection<LotEntryRow> Entries { get; } = new();
    public string SearchText { get => _search; set { if (SetProperty(ref _search, value)) Filter(); } }
    public string DisposalQuantityText { get => _disposalQuantity; set => SetProperty(ref _disposalQuantity, value); }
    public string ReasonText { get => _reason; set => SetProperty(ref _reason, value); }
    public StockLotRow? SelectedLot { get => _selected; set { if (SetProperty(ref _selected, value)) { OnPropertyChanged(nameof(SelectedText)); _ = LoadEntriesAsync(); } } }
    public string SelectedText => SelectedLot == null ? "Hareketleri görmek için bir parti seçin." :
        $"Parti #{SelectedLot.Id} • {SelectedLot.ProductName} / {SelectedLot.LotNumber} • {SelectedLot.Status} • Kaynak: {SelectedLot.Source}";
    public string Summary => $"{_all.Count} parti • {_all.Count(l => l.RemainingQuantity > 0 && l.IsExpired)} süresi geçmiş • {_all.Count(l => l.RemainingQuantity > 0 && l.IsOnHold)} kontrol bekliyor • {_all.Count(l => l.RemainingQuantity > 0 && !l.ExpiresOn.HasValue)} STT bilinmiyor";
    public string ReconciliationText { get; private set; } = string.Empty;
    public ICommand ClearActionCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand DisposeCommand { get; }
    public ICommand HoldCommand { get; }
    public ICommand ReleaseCommand { get; }
    private void Filter()
    {
        var id = SelectedLot?.Id; Lots.Clear();
        foreach (var row in _all.Where(l => string.IsNullOrWhiteSpace(SearchText) ||
            ($"#{l.Id} " + l.ProductName + " " + l.LotNumber).Contains(SearchText, StringComparison.OrdinalIgnoreCase))) Lots.Add(row);
        SelectedLot = Lots.FirstOrDefault(l => l.Id == id);
    }
    private async Task LoadAsync()
    {
        using var draftPause = _draft?.Pause();
        try
        {
            var (data, products) = await ServiceLocator.RunAsync(async uow =>
                (await new StockLotService(uow).GetLotsAsync(), await uow.Products.ListReadOnlyAsync(p => true)));
            _all = data.Select(l => new StockLotRow(l)).ToList();
            var cards = products.Concat(data.Select(l => l.Product)).DistinctBy(p => p.Id);
            var mismatch = cards.Count(p => data.Where(l => l.ProductId == p.Id).Sum(l => l.RemainingQuantity) != p.StockQuantity);
            ReconciliationText = mismatch == 0 ? "Parti toplamları ürün stoklarıyla mutabık." : $"{mismatch} üründe parti/stok farkı var; stok işlemi yapmadan kayıtları inceleyin.";
            Filter(); OnPropertyChanged(nameof(Summary)); OnPropertyChanged(nameof(ReconciliationText));
        }
        catch (Exception ex) { NotificationService.Error(ex.Message, "Parti listesi yüklenemedi"); }
    }
    private async Task LoadEntriesAsync()
    {
        var id = SelectedLot?.Id; Entries.Clear(); if (!id.HasValue) return;
        try
        {
            var data = await ServiceLocator.RunAsync(uow => new StockLotService(uow).GetEntriesAsync(id.Value));
            if (SelectedLot?.Id != id) return;
            foreach (var entry in data.OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id))
                Entries.Add(new LotEntryRow(entry.OccurredAt, entry.Quantity, entry.StockMovement?.Notes ?? "Açılış / kaynak kaydı"));
        }
        catch (Exception ex) { NotificationService.Error(ex.Message, "Parti hareketleri yüklenemedi"); }
    }
    private async Task DisposeAsync()
    {
        await Initialization;
        if (_busy) return;
        if (SelectedLot == null) { NotificationService.Error("Önce bir parti seçin."); return; }
        _busy = true; OnPropertyChanged(nameof(CanEdit));
        try
        {
            _draft?.BeforeSubmit("Lot.Disposal");
            await _operations.DisposeLotAsync(SelectedLot.Id, InputParser.ParseDecimal(DisposalQuantityText), ReasonText, _disposalRequestId);
            _draft?.Complete();
            _disposalRequestId = Guid.NewGuid().ToString("N");
            ReasonText = string.Empty; DisposalQuantityText = string.Empty;
            await LoadAsync(); NotificationService.Success("Seçilen partinin fire / imha kaydı oluşturuldu.");
        }
        catch (Exception ex) { _draft?.RejectConflict(ex); NotificationService.Error($"Fire kaydı tamamlanamadı veya sonucu doğrulanamadı. Form korunuyor; aynı bilgilerle yeniden deneyebilirsiniz.\n{ex.Message}", "Parti fire kaydı"); }
        finally { _busy = false; OnPropertyChanged(nameof(CanEdit)); }
    }
    private async Task SetHoldAsync(bool hold)
    {
        if (_busy) return;
        if (SelectedLot == null) { NotificationService.Error("Önce bir parti seçin."); return; }
        _busy = true; OnPropertyChanged(nameof(CanEdit));
        try
        {
            var id = SelectedLot.Id;
            await ServiceLocator.RunAsync(uow => new StockLotService(uow).SetHoldAsync(id, hold, ReasonText));
            ReasonText = string.Empty; await LoadAsync();
            NotificationService.Success(hold ? "Parti satışa kapatıldı." : "Kontrol kaydedildi. Tarihi geçmemiş stok satışa açıldı.");
        }
        catch (Exception ex) { NotificationService.Error(ex.Message, "Parti kontrolü"); }
        finally { _busy = false; OnPropertyChanged(nameof(CanEdit)); }
    }
}

public class StockLotRow(StockLot lot)
{
    public int Id => lot.Id;
    public string ProductName => lot.Product.Name;
    public string LotNumber => lot.LotNumber;
    public string DisplayLotNumber => $"#{lot.Id} / {lot.LotNumber}";
    public DateTime? ExpiresOn => lot.ExpiresOn;
    public string ProductionText => lot.ProductionDate?.ToString("dd.MM.yyyy") ?? "Bilinmiyor";
    public string ExpiryText => lot.ExpiresOn?.ToString("dd.MM.yyyy") ?? "Bilinmiyor";
    public decimal RemainingQuantity => lot.RemainingQuantity;
    public string Unit => lot.Product.Unit == ProductUnit.Kilogram ? "kg" : "adet";
    public bool IsOnHold => lot.IsOnHold;
    public bool IsExpired => lot.ExpiresOn?.Date < DateTime.Today;
    public string Status => RemainingQuantity == 0 ? "Tükendi" : IsExpired ? "Süresi geçmiş" : lot.IsOnHold ? "Kontrol bekliyor" : !lot.ExpiresOn.HasValue ? "STT bilinmiyor" : "Satılabilir";
    public string Source => lot.SourceType switch
    {
        "Opening" or "LegacyOpening" => "Açılış / eski stok, tarih bilinmiyor",
        "UnverifiedReturn" => "Satış iadesi; birden fazla kaynak parti, teyit bekliyor",
        "LegacyRecovery" => "Eski işlemin iadesi; kaynak teyidi bekliyor",
        "CustomerReturn" => "Satış iadesi / " + lot.ParentLot?.LotNumber,
        "PurchaseInvoice" => "Alış faturası",
        "CarcassBatch" => "Karkas parçalama",
        _ => "Stok girişi / düzeltme"
    };
}
public record LotEntryRow(DateTime Date, decimal Quantity, string Description);
