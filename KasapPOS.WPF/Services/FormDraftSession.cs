using System.Collections;
using System.IO;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Reflection;
using System.Text.Json;
using KasapPOS.Core;
using KasapPOS.WPF.ViewModels;

namespace KasapPOS.WPF.Services;

public sealed record DraftChoice(string Collection, string IdProperty = "Id");
public sealed record DraftRows(Type RowType, string Handler, string[] IntentFields);
public sealed record DraftSpec(string Kind, string[] Fields, Dictionary<string, DraftChoice> Choices,
    Dictionary<string, DraftRows> Rows, string[] Recalculate);
public class DraftSnapshot
{
    public int Version { get; set; } = 1;
    public string RequestId { get; set; } = string.Empty;
    public Dictionary<string, JsonElement> Fields { get; set; } = new();
    public Dictionary<string, JsonElement> Choices { get; set; } = new();
    public Dictionary<string, List<JsonElement>> Rows { get; set; } = new();
}

public sealed class FormDraftSession
{
    private readonly ViewModelBase _vm;
    private readonly DraftSpec _spec;
    private readonly FormDraftStore _store;
    private readonly Func<string> _key;
    private readonly Action<string> _setKey;
    private readonly Func<bool> _busy;
    private readonly Action<CommittedDraft>? _recovered;
    private readonly List<INotifyPropertyChanged> _watched = [];
    private long _revision;
    private int _paused;
    private bool _loaded, _ready, _conflict, _resetCheckpoint, _loadFailed;
    private string? _lastJson, _submitted, _scope;
    private DraftSnapshot? _initial;
    public bool Ready => _ready;
    public bool CanManage => !_busy();
    public bool HasAttempt => _submitted != null;

    public FormDraftSession(ViewModelBase vm, DraftSpec spec, Func<string> key, Action<string> setKey,
        Func<bool> busy, FormDraftStore? store = null, Action<CommittedDraft>? recovered = null)
    {
        _vm = vm; _spec = spec; _key = key; _setKey = setKey; _busy = busy;
        _store = store ?? new FormDraftStore(); _recovered = recovered;
        vm.PropertyChanged += (_, e) => { if (spec.Fields.Contains(e.PropertyName) || spec.Choices.ContainsKey(e.PropertyName ?? "")) Changed(); };
        foreach (var name in spec.Rows.Keys)
            ((INotifyCollectionChanged)Get(name)!).CollectionChanged += (_, _) => { WatchRows(); Changed(); };
        WatchRows(); vm.AttachDraft(this);
    }
    private object? Get(string name) => _vm.GetType().GetProperty(name)!.GetValue(_vm);
    private void Set(string name, object? value) => _vm.GetType().GetProperty(name)!.SetValue(_vm, value);
    private void Status(string text) => _vm.SetDraftStatus(text);
    public IDisposable Pause()
    {
        _paused++; return new PauseScope(() =>
        {
            _paused--;
            if (_paused != 0 || !_ready) return;
            if (_resetCheckpoint) { _lastJson = JsonSerializer.Serialize(Capture()); _resetCheckpoint = false; }
            else Changed();
        });
    }
    private void WatchRows()
    {
        foreach (var row in _watched) row.PropertyChanged -= RowChanged;
        _watched.Clear();
        foreach (var name in _spec.Rows.Keys)
        foreach (var row in ((IEnumerable)Get(name)!).OfType<INotifyPropertyChanged>())
        { row.PropertyChanged += RowChanged; _watched.Add(row); }
    }
    private void RowChanged(object? sender, PropertyChangedEventArgs args) => Changed();
    private DraftSnapshot Capture() => new()
    {
        RequestId = _key(),
        Fields = _spec.Fields.ToDictionary(n => n, n => JsonSerializer.SerializeToElement(Get(n), _vm.GetType().GetProperty(n)!.PropertyType)),
        Choices = _spec.Choices.Keys.ToDictionary(n => n, n => JsonSerializer.SerializeToElement(Get(n), _vm.GetType().GetProperty(n)!.PropertyType)),
        Rows = _spec.Rows.ToDictionary(p => p.Key, p => ((IEnumerable)Get(p.Key)!).Cast<object>().Select(r => JsonSerializer.SerializeToElement(r, p.Value.RowType)).ToList())
    };
    private string Identity(DraftSnapshot state)
    {
        var fields = _spec.Fields.Where(n => !(_spec.Kind == "carcass" && state.Fields["UseInvoiceSource"].GetBoolean() && n is "SupplierNameText" or "PurchasePricePerKgText"))
            .ToDictionary(n => n, n => state.Fields[n]);
        return OperationRequest.Fingerprint(JsonSerializer.Serialize(new
        {
            Fields = fields,
            Choices = _spec.Choices.ToDictionary(p => p.Key, p => state.Choices[p.Key].ValueKind == JsonValueKind.Null ? (int?)null : state.Choices[p.Key].GetProperty(p.Value.IdProperty).GetInt32()),
            Rows = _spec.Rows.ToDictionary(p => p.Key, p => state.Rows[p.Key].Select(row => p.Value.IntentFields.ToDictionary(n => n, n => row.GetProperty(n))).ToList())
        }));
    }
    private bool Meaningful(DraftSnapshot state) => _spec.Kind switch
    {
        "sale" => state.Rows["Cart"].Count > 0 || Text(state, "BarcodeInput") != "" || Text(state, "CashReceivedText") != "",
        "customer" or "supplier" => Text(state, "PaymentAmountText") != "",
        "disposal" => Text(state, "DisposalQuantityText") != "" || Text(state, "ReasonText") != "",
        "invoice" => state.Rows["Lines"].Count > 0 ? _initial == null || Identity(state) != Identity(_initial) : Text(state, "InvoiceNumberText") != "" || Text(state, "NotesText") != "" || Text(state, "PaidAmountText") != "",
        "stock" => state.Rows["Lines"].Count > 0 ? _initial == null || Identity(state) != Identity(_initial) : Text(state, "InvoiceNumberText") != "" || Text(state, "NotesText") != "",
        _ => state.Rows["Cuts"].Count > 0 ? _initial == null || Identity(state) != Identity(_initial) : Text(state, "BatchNumberText") != "" || Text(state, "NotesText") != ""
    };
    private static string Text(DraftSnapshot state, string name) => state.Fields[name].GetString()?.Trim() ?? "";
    private void Changed()
    {
        if (!_ready || _paused > 0 || _busy() || _resetCheckpoint) return;
        try { SaveCurrent(); }
        catch (Exception ex) { Fault(ex); }
    }
    private void SaveCurrent()
    {
        var snapshot = Capture(); var json = JsonSerializer.Serialize(snapshot);
        if (json == _lastJson) return;
        _revision = _store.Save(_spec.Kind, _revision, snapshot.RequestId,
            Meaningful(snapshot) || HasAttempt ? json : null, _submitted, _scope);
        _lastJson = json;
        Status(Meaningful(snapshot) || HasAttempt ? (HasAttempt ? "İstek ve taslak kaydedildi; sonucu belirsiz işlem aynı kimlikle korunuyor." : "Taslak bu kullanıcı için kaydedildi.") : "");
    }
    private void Fault(Exception ex)
    {
        _ready = false; _conflict = ex is DraftConflictException;
        var detail = ex switch
        {
            JsonException => "Taslak içeriği okunamıyor. Ham kayıt korundu; yeniden kontrol edin veya taslağı temizleyin.",
            IOException => "Dosyaya erişilemedi. Disk alanını ve dosya erişimini kontrol edip yeniden deneyin.",
            Microsoft.Data.Sqlite.SqliteException => "Veritabanına erişilemedi. Disk ve dosya erişimini kontrol edip yeniden deneyin.",
            _ => ex.Message
        };
        System.Diagnostics.Trace.WriteLine(ex);
        Status("Taslak korunamadı; yeni kayıt durduruldu. " + detail);
    }
    public void Start()
    {
        if (_ready) return;
        _resetCheckpoint = false;
        _initial ??= Capture();
        _loadFailed = true;
        _paused++;
        try
        {
            var row = _store.Load(_spec.Kind); _revision = row?.Revision ?? 0; _loaded = true;
            _submitted = row?.SubmittedIdentity; _scope = row?.SubmittedScope;
            if (row?.PayloadJson == null) { _ready = true; _loadFailed = false; _lastJson = JsonSerializer.Serialize(Capture()); Status(""); return; }
            if (row.SchemaVersion != 1 || row.PayloadJson.Length > 1_000_000) throw new InvalidOperationException("Taslak sürümü desteklenmiyor; ham kayıt değiştirilmedi.");
            var state = JsonSerializer.Deserialize<DraftSnapshot>(row.PayloadJson) ?? throw new InvalidOperationException("Taslak boş.");
            if (state.Version != 1 || string.IsNullOrWhiteSpace(state.RequestId) || OperationRequest.Normalize(state.RequestId) != row.RequestId ||
                !state.Fields.Keys.ToHashSet().SetEquals(_spec.Fields) || !state.Choices.Keys.ToHashSet().SetEquals(_spec.Choices.Keys) ||
                !state.Rows.Keys.ToHashSet().SetEquals(_spec.Rows.Keys) || state.Rows.Values.Any(rows => rows.Count > 1000))
                throw new InvalidOperationException("Taslak yapısı uyumsuz; ham kayıt korundu.");
            if (_scope != null && !DraftForms.AllowedScopes(_spec.Kind).Contains(_scope))
                throw new InvalidOperationException("Taslağın işlem türü uyumsuz; ham kayıt korundu.");
            var committed = _scope == null ? null : _store.FindCommitted(state.RequestId, _scope);
            if (committed != null && _submitted == Identity(state))
            {
                _revision = _store.Save(_spec.Kind, _revision, null, null, null, null);
                _submitted = null; _scope = null; _ready = true; _loadFailed = false;
                _setKey(Guid.NewGuid().ToString("N")); _recovered?.Invoke(committed);
                _lastJson = JsonSerializer.Serialize(Capture());
                Status($"Önceki işlem kayıtlı: {committed.Reference}. Tekrar uygulanmadı; yeni form açıldı.");
                return;
            }
            Restore(state); _ready = true; _loadFailed = false; _lastJson = JsonSerializer.Serialize(Capture());
            if (committed != null)
            {
                _ready = false; _conflict = true;
                Status($"Önceki işlem {committed.Reference} kayıtlı. Değiştirilmiş taslak korundu; yeni işlem için formu temizleyin.");
            }
            else Status(HasAttempt ? "Önceki isteğin taslağı geri yüklendi. Bilgileri kontrol edin; aynı kimlikle tekrar deneyebilirsiniz." : "Kaydedilmemiş taslak geri yüklendi. Henüz işlem yapılmadı.");
        }
        catch (Exception ex) { Fault(ex); }
        finally { _paused--; }
    }
    public void BeforeSubmit(string scope)
    {
        if (!_ready) throw new InvalidOperationException("Taslak güvenli değil; önce üstteki taslak kurtarma alanını kullanın.");
        try
        {
            var state = Capture(); var json = JsonSerializer.Serialize(state);
            var previous = _store.FindCommitted(state.RequestId, _scope ?? scope);
            if (previous != null && (_submitted == null || _submitted != Identity(state) || _scope != scope))
                throw new DraftConflictException();
            _revision = _store.Save(_spec.Kind, _revision, state.RequestId, json, Identity(state), scope);
            _submitted = Identity(state); _scope = scope; _lastJson = json;
        }
        catch (Exception ex) { Fault(ex); throw; }
    }
    public void RejectConflict(Exception error)
    {
        if (error is not (OperationConflictException or SaleRequestConflictException)) return;
        try { _revision = _store.Save(_spec.Kind, _revision, _key(), JsonSerializer.Serialize(Capture()), null, _scope); _submitted = null; }
        catch (Exception ex) { Fault(ex); }
        _ready = false; _conflict = true; Status("Önceki istek zaten farklı bilgilerle kayıtlı. Değiştirilen taslak korundu; geçmişi kontrol edin.");
    }
    public void Complete()
    {
        try { _revision = _store.Save(_spec.Kind, _revision, null, null, null, null); Status(""); }
        catch (Exception ex) { Fault(ex); }
        _submitted = null; _scope = null; _lastJson = null; _resetCheckpoint = true;
    }
    public bool TryReset()
    {
        if (_resetCheckpoint || _paused > 1) return true;
        try
        {
            if (!_loaded) { var row = _store.Load(_spec.Kind); _revision = row?.Revision ?? 0; _loaded = true; }
            _revision = _store.Save(_spec.Kind, _revision, null, null, null, null, archive: true);
            _submitted = null; _scope = null; _ready = true; _loadFailed = false; _conflict = false; _resetCheckpoint = true; Status(""); return true;
        }
        catch (Exception ex) { Fault(ex); return false; }
    }
    public void Retry()
    {
        if (!CanManage) return;
        if (_conflict)
        {
            if (!NotificationService.Confirm("Taslağı yeniden yükle", "Bu penceredeki değişiklikler yerine veritabanındaki son taslak yüklenecek.", "Yeniden Yükle")) return;
            _loaded = false; _conflict = false; Start(); return;
        }
        if (!_loaded || _loadFailed) { Start(); return; }
        try { _ready = true; _resetCheckpoint = false; _lastJson = null; SaveCurrent(); Status("Taslak kaydı yeniden doğrulandı."); }
        catch (Exception ex) { Fault(ex); }
    }
    public void Discard()
    {
        if (!CanManage) return;
        if (!NotificationService.Confirm("Taslağı temizle", "Taslak arşivlenip form temizlenecek. Sonucu belirsiz bir işlem varsa önce geçmişi kontrol edin.", "Taslağı Temizle", "Vazgeç", ConfirmTone.Danger)) return;
        using var pause = Pause();
        if (!TryReset() || _initial == null) return;
        Restore(_initial); _setKey(Guid.NewGuid().ToString("N"));
    }
    private void Restore(DraftSnapshot state)
    {
        _setKey(state.RequestId);
        // Mode setters can reset source/price; apply the mode before selections.
        if (state.Fields.TryGetValue("UseInvoiceSource", out var mode)) Set("UseInvoiceSource", mode.GetBoolean());
        foreach (var choice in _spec.Choices)
        {
            var json = state.Choices[choice.Key];
            if (json.ValueKind == JsonValueKind.Null) { Set(choice.Key, null); continue; }
            var id = json.GetProperty(choice.Value.IdProperty).GetInt32();
            var list = (IList)Get(choice.Value.Collection)!;
            var found = list.Cast<object>().FirstOrDefault(o => (int)o.GetType().GetProperty(choice.Value.IdProperty)!.GetValue(o)! == id);
            if (found == null)
            {
                if (choice.Key == "SelectedLot") found = new StockLotRow(new StockLot { Id = id, LotNumber = json.GetProperty("LotNumber").GetString() ?? "Taslak partisi",
                    Product = new Product { Name = json.GetProperty("ProductName").GetString() ?? "Eski ürün", IsActive = false } });
                else found = JsonSerializer.Deserialize(json.GetRawText(), _vm.GetType().GetProperty(choice.Key)!.PropertyType);
                if (found != null) list.Add(found);
            }
            Set(choice.Key, found);
        }
        foreach (var field in _spec.Fields.Where(n => n != "UseInvoiceSource"))
            Set(field, JsonSerializer.Deserialize(state.Fields[field].GetRawText(), _vm.GetType().GetProperty(field)!.PropertyType));
        foreach (var spec in _spec.Rows)
        {
            var list = (IList)Get(spec.Key)!;
            var method = _vm.GetType().GetMethod(spec.Value.Handler, BindingFlags.Instance | BindingFlags.NonPublic);
            var handler = method == null ? null : (PropertyChangedEventHandler)Delegate.CreateDelegate(typeof(PropertyChangedEventHandler), _vm, method);
            foreach (var old in list.OfType<INotifyPropertyChanged>()) if (handler != null) old.PropertyChanged -= handler;
            list.Clear();
            foreach (var json in state.Rows[spec.Key])
            {
                var row = JsonSerializer.Deserialize(json.GetRawText(), spec.Value.RowType) ?? throw new InvalidOperationException("Taslak satırı okunamadı.");
                if (spec.Key != "Cart" && json.TryGetProperty("ProductId", out var productId) && productId.GetInt32() > 0 && Get("Products") is IList products &&
                    products.Cast<object>().All(p => (int)p.GetType().GetProperty("Id")!.GetValue(p)! != productId.GetInt32()))
                    products.Add(new ProductOption { Id = productId.GetInt32(), Name = $"#{productId.GetInt32()} (taslaktaki eski ürün)", Unit = "kg" });
                list.Add(row); if (row is INotifyPropertyChanged notifying && handler != null) notifying.PropertyChanged += handler;
            }
        }
        foreach (var name in _spec.Recalculate) _vm.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(_vm, null);
        WatchRows();
    }
    private sealed class PauseScope(Action dispose) : IDisposable { public void Dispose() => dispose(); }
}
