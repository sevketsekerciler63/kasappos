using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using KasapPOS.Core;
using KasapPOS.WPF.Helpers;
using KasapPOS.WPF.Views;
using KasapPOS.WPF.Services;

namespace KasapPOS.WPF.ViewModels;

public class SupplierListViewModel : ViewModelBase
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

    public ICommand NewPaymentCommand { get; }
    private readonly InternalWriteOperations _operations;
    public SupplierListViewModel() : this(new InternalWriteOperations()) { }
    public SupplierListViewModel(InternalWriteOperations operations, FormDraftStore? draftStore = null)
    {
        _operations = operations;
        NewPaymentCommand = new RelayCommand(_ =>
        {
            if (_saving) return;
            using var draftPause = _draft?.Pause();
            if (_draft != null && !_draft.TryReset()) return;
            PaymentAmountText = string.Empty;
            _requestId = Guid.NewGuid().ToString("N");
        });
        AddCommand = new RelayCommand(async _ => await AddSupplierAsync());
        EditCommand = new RelayCommand(async parameter => await EditSupplierAsync(parameter));
        DeleteCommand = new RelayCommand(async parameter => await DeleteSupplierAsync(parameter));
        RefreshCommand = new RelayCommand(async _ => await LoadSuppliersAsync());
        RecordPaymentCommand = new RelayCommand(async _ => await RecordPaymentAsync());

        PaymentMethods = new ObservableCollection<PaymentMethodOption>
        {
            new() { Value = PaymentMethod.Nakit, Name = "Nakit" },
            new() { Value = PaymentMethod.Kart, Name = "Kart" }
        };
        SelectedPaymentMethod = PaymentMethod.Nakit;

        _draft = new FormDraftSession(this, DraftForms.Spec("supplier"), () => _requestId, value => _requestId = value, () => _saving, draftStore);
        Initialization = InitializeDraftAsync();
    }

    private async Task InitializeDraftAsync()
    {
        await LoadSuppliersAsync();
        _draft?.Start();
    }

    public ObservableCollection<SupplierListItem> Suppliers { get; } = new();
    public ObservableCollection<SupplierTransactionRow> Transactions { get; } = new();
    public ObservableCollection<SupplierInvoiceRow> Invoices { get; } = new();
    public ObservableCollection<PaymentMethodOption> PaymentMethods { get; }

    private SupplierListItem? _selectedSupplier;
    public SupplierListItem? SelectedSupplier
    {
        get => _selectedSupplier;
        set
        {
            if (SetProperty(ref _selectedSupplier, value))
            {
                OnPropertyChanged(nameof(HasSelectedSupplier));
                OnPropertyChanged(nameof(HasDebt));
                OnPropertyChanged(nameof(HasCredit));
                OnPropertyChanged(nameof(HasNoBalance));
                OnPropertyChanged(nameof(BalanceCaption));
                OnPropertyChanged(nameof(BalanceDisplay));
                NotifyDetailsChanged();
                _ = LoadSupplierDetailsAsync();
            }
        }
    }

    private string _paymentAmountText = string.Empty;
    public string PaymentAmountText
    {
        get => _paymentAmountText;
        set => SetProperty(ref _paymentAmountText, value);
    }

    private PaymentMethod _selectedPaymentMethod;
    public PaymentMethod SelectedPaymentMethod
    {
        get => _selectedPaymentMethod;
        set => SetProperty(ref _selectedPaymentMethod, value);
    }

    public bool HasSuppliers => Suppliers.Count > 0;
    public bool HasSelectedSupplier => SelectedSupplier != null;
    public bool HasDebt => SelectedSupplier?.TotalDebt > 0;
    public bool HasCredit => SelectedSupplier?.TotalDebt < 0;
    public bool HasNoBalance => SelectedSupplier != null && SelectedSupplier.TotalDebt == 0;
    public bool HasTransactions => Transactions.Count > 0;
    public bool HasInvoices => Invoices.Count > 0;

    public string BalanceCaption => HasCredit
        ? "Tedarikçi Alacağı"
        : HasDebt ? "Tedarikçiye Borç" : "Bakiye";

    public string BalanceDisplay => $"{Math.Abs(SelectedSupplier?.TotalDebt ?? 0):N2} ₺";

    public string SupplierCountText => $"{Suppliers.Count} tedarikçi";
    public string TransactionCountText => $"{Transactions.Count} hareket";
    public string InvoiceCountText => $"{Invoices.Count} fatura";

    public ICommand AddCommand { get; }
    public ICommand EditCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand RecordPaymentCommand { get; }

    private async Task LoadSuppliersAsync(int? selectSupplierId = null)
    {
        using var draftPause = _draft?.Pause();
        try
        {
            var idToSelect = selectSupplierId ?? SelectedSupplier?.Id;
            var suppliers = await ServiceLocator.RunAsync(async uow =>
                (await ServiceLocator.CreateSupplierService(uow).GetAllSuppliersAsync()).ToList());

            Suppliers.Clear();
            foreach (var supplier in suppliers)
            {
                Suppliers.Add(SupplierListItem.FromEntity(supplier));
            }

            OnPropertyChanged(nameof(HasSuppliers));
            OnPropertyChanged(nameof(SupplierCountText));
            SelectedSupplier = Suppliers.FirstOrDefault(s => s.Id == idToSelect) ?? Suppliers.FirstOrDefault();
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Tedarikçiler yüklenemedi:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task LoadSupplierDetailsAsync()
    {
        var supplier = SelectedSupplier;
        if (supplier == null)
        {
            Transactions.Clear();
            Invoices.Clear();
            NotifyDetailsChanged();
            return;
        }

        try
        {
            var (transactions, invoices) = await ServiceLocator.RunAsync(async uow =>
            {
                var service = ServiceLocator.CreateSupplierService(uow);
                var transactionTask = service.GetSupplierTransactionsAsync(supplier.Id);
                var invoiceTask = service.GetSupplierInvoicesAsync(supplier.Id);
                await Task.WhenAll(transactionTask, invoiceTask);
                return (await transactionTask, await invoiceTask);
            });

            if (SelectedSupplier?.Id != supplier.Id)
            {
                return;
            }

            Transactions.Clear();
            foreach (var transaction in transactions)
            {
                Transactions.Add(SupplierTransactionRow.FromEntity(transaction));
            }

            Invoices.Clear();
            foreach (var invoice in invoices)
            {
                Invoices.Add(SupplierInvoiceRow.FromEntity(invoice));
            }

            NotifyDetailsChanged();
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Tedarikçi hareketleri yüklenemedi:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task AddSupplierAsync()
    {
        var dialog = new SupplierEditWindow
        {
            Owner = Application.Current.MainWindow
        };

        if (dialog.ShowDialog() != true || dialog.Result == null)
        {
            return;
        }

        try
        {
            var created = await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateSupplierService(uow).CreateSupplierAsync(dialog.Result));

            NotificationService.Show("Tedarikçi başarıyla eklendi.", "İşlem Başarılı",
                MessageBoxButton.OK, MessageBoxImage.Information);
            await LoadSuppliersAsync(created.Id);
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Tedarikçi eklenemedi:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task EditSupplierAsync(object? parameter)
    {
        var item = parameter as SupplierListItem ?? SelectedSupplier;
        if (item == null)
        {
            NotificationService.Show("Düzenlemek için bir tedarikçi seçin.", "Uyarı",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var supplier = await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateSupplierService(uow).GetSupplierByIdAsync(item.Id));

            if (supplier == null)
            {
                NotificationService.Show("Tedarikçi bulunamadı.", "Hata",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var dialog = new SupplierEditWindow(supplier)
            {
                Owner = Application.Current.MainWindow
            };

            if (dialog.ShowDialog() != true || dialog.Result == null)
            {
                return;
            }

            await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateSupplierService(uow).UpdateSupplierAsync(dialog.Result));

            NotificationService.Show("Tedarikçi bilgileri güncellendi.", "İşlem Başarılı",
                MessageBoxButton.OK, MessageBoxImage.Information);
            await LoadSuppliersAsync(supplier.Id);
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Tedarikçi güncellenemedi:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task DeleteSupplierAsync(object? parameter)
    {
        var item = parameter as SupplierListItem ?? SelectedSupplier;
        if (item == null)
        {
            NotificationService.Show("Silmek için bir tedarikçi seçin.", "Uyarı",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (item.TotalDebt > 0)
        {
            NotificationService.Show(
                $"Tedarikçiye borç bulunduğu için silinemez. Borç: {item.TotalDebt:N2} ₺.",
                "Silinemez", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (item.TotalDebt < 0)
        {
            NotificationService.Show(
                $"Tedarikçiden alacak bulunduğu için silinemez. Alacak: {Math.Abs(item.TotalDebt):N2} ₺.",
                "Silinemez", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!NotificationService.Confirm(
                "Tedarikçiyi Sil",
                $"'{item.Name}' tedarikçisini silmek istediğinize emin misiniz?",
                "Tedarikçiyi Sil",
                "Vazgeç",
                ConfirmTone.Danger))
        {
            return;
        }

        try
        {
            await ServiceLocator.RunAsync(async uow =>
                await ServiceLocator.CreateSupplierService(uow).DeleteSupplierAsync(item.Id));

            NotificationService.Show("Tedarikçi silindi.", "İşlem Başarılı",
                MessageBoxButton.OK, MessageBoxImage.Information);
            await LoadSuppliersAsync();
        }
        catch (Exception ex)
        {
            NotificationService.Show($"Tedarikçi silinemedi:\n{ex.Message}", "Hata",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private Task RecordPaymentAsync() => GuardWriteAsync(RecordPaymentAsyncCore);

    private async Task RecordPaymentAsyncCore()
    {
        await Initialization;
        if (SelectedSupplier == null)
        {
            NotificationService.Show("Ödeme için bir tedarikçi seçin.", "Uyarı",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_draft?.HasAttempt != true && SelectedSupplier.TotalDebt <= 0)
        {
            NotificationService.Show("Tedarikçiye ödenecek borç bulunmuyor.", "Uyarı",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var amount = InputParser.ParseDecimal(PaymentAmountText);
        if (amount <= 0)
        {
            NotificationService.Show("Geçerli bir ödeme tutarı girin.", "Geçersiz Tutar",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_draft?.HasAttempt != true && amount > SelectedSupplier.TotalDebt)
        {
            NotificationService.Show(
                $"Ödeme tutarı tedarikçi borcundan fazla olamaz.\nMevcut borç: {SelectedSupplier.TotalDebt:N2} ₺",
                "Geçersiz Tutar",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var supplierId = SelectedSupplier.Id;
        var method = SelectedPaymentMethod;
        var recorded = false;
        try
        {
            _draft?.BeforeSubmit("Supplier.Payment");
            await _operations.PaySupplierAsync(supplierId, amount, method, _requestId);

            recorded = true;
            _draft?.Complete();
            _requestId = Guid.NewGuid().ToString("N");
            PaymentAmountText = string.Empty;
            NotificationService.Show($"{amount:N2} ₺ tedarikçi ödemesi kaydedildi.", "Ödeme Başarılı",
                MessageBoxButton.OK, MessageBoxImage.Information);
            await LoadSuppliersAsync(supplierId);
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

    private void NotifyDetailsChanged()
    {
        OnPropertyChanged(nameof(HasTransactions));
        OnPropertyChanged(nameof(HasInvoices));
        OnPropertyChanged(nameof(TransactionCountText));
        OnPropertyChanged(nameof(InvoiceCountText));
    }
}

public class SupplierListItem
{
    public int Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string ContactName { get; init; } = string.Empty;
    public string Phone { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    public string Address { get; init; } = string.Empty;
    public string TaxNumber { get; init; } = string.Empty;
    public string TaxOffice { get; init; } = string.Empty;
    public string Notes { get; init; } = string.Empty;
    public decimal TotalDebt { get; init; }
    public bool IsActive { get; init; }

    public string BalanceText => TotalDebt > 0
        ? $"{TotalDebt:N2} ₺ borç"
        : TotalDebt < 0
            ? $"{Math.Abs(TotalDebt):N2} ₺ alacak"
            : "0,00 ₺";

    public static SupplierListItem FromEntity(Supplier supplier) => new()
    {
        Id = supplier.Id,
        Name = supplier.Name,
        ContactName = supplier.ContactName ?? "-",
        Phone = supplier.Phone ?? "-",
        Email = supplier.Email ?? "-",
        Address = supplier.Address ?? "-",
        TaxNumber = supplier.TaxNumber ?? "-",
        TaxOffice = supplier.TaxOffice ?? "-",
        Notes = supplier.Notes ?? string.Empty,
        TotalDebt = supplier.TotalDebt,
        IsActive = supplier.IsActive
    };
}

public class SupplierTransactionRow
{
    public DateTime Date { get; init; }
    public SupplierTransactionType Type { get; init; }
    public string TypeText { get; init; } = string.Empty;
    public decimal Amount { get; init; }
    public string AmountText { get; init; } = string.Empty;
    public bool IsIncrease { get; init; }
    public string PaymentText { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;

    public static SupplierTransactionRow FromEntity(SupplierTransaction transaction) => new()
    {
        Date = transaction.TransactionDate,
        Type = transaction.Type,
        TypeText = transaction.Type switch
        {
            SupplierTransactionType.Borc => "Borç",
            SupplierTransactionType.Odeme => "Ödeme",
            SupplierTransactionType.Iade => "İade",
            SupplierTransactionType.Duzeltme => "Düzeltme",
            _ => transaction.Type.ToString()
        },
        Amount = transaction.Amount,
        AmountText = transaction.Amount >= 0
            ? $"+{transaction.Amount:N2} ₺"
            : $"{transaction.Amount:N2} ₺",
        IsIncrease = transaction.Amount >= 0,
        PaymentText = transaction.PaymentMethod switch
        {
            PaymentMethod.Nakit => "Nakit",
            PaymentMethod.Kart => "Kart",
            _ => "-"
        },
        Description = transaction.Description ?? string.Empty
    };
}

public class SupplierInvoiceRow
{
    public int Id { get; init; }
    public string InvoiceNumber { get; init; } = string.Empty;
    public DateTime InvoiceDate { get; init; }
    public decimal Subtotal { get; init; }
    public decimal VatAmount { get; init; }
    public decimal TotalAmount { get; init; }
    public decimal PaidAmount { get; init; }
    public PurchaseInvoiceStatus Status { get; init; }

    public string DateText => InvoiceDate.ToString("dd.MM.yyyy");
    public string PaidText => $"{PaidAmount:N2} ₺";
    public string TotalText => $"{TotalAmount:N2} ₺";
    public string DebtText => Status == PurchaseInvoiceStatus.IptalEdildi
        ? "-"
        : $"{Math.Max(0, TotalAmount - PaidAmount):N2} ₺";
    public string StatusText => Status == PurchaseInvoiceStatus.IptalEdildi
        ? "İptal Edildi"
        : "Tamamlandı";
    public bool IsCancelled => Status == PurchaseInvoiceStatus.IptalEdildi;

    public static SupplierInvoiceRow FromEntity(PurchaseInvoice invoice) => new()
    {
        Id = invoice.Id,
        InvoiceNumber = invoice.InvoiceNumber,
        InvoiceDate = invoice.InvoiceDate,
        Subtotal = invoice.Subtotal,
        VatAmount = invoice.VatAmount,
        TotalAmount = invoice.TotalAmount,
        PaidAmount = invoice.PaidAmount,
        Status = invoice.Status
    };
}
